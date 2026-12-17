using System.Diagnostics;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Native;

namespace Capri.Desktop.Core.Supervision;

public enum ManagedChildKind
{
    Brain,
    Avatar,
}

public enum ManagedChildState
{
    Stopped,
    Starting,
    Running,
    Restarting,
    Faulted,
}

public sealed record SupervisorOptions(
    string BrainPipeName,
    string AvatarPipeName,
    string DesktopPipeName,
    bool EnableAvatar = true,
    bool AvatarHeadlessIpc = false,
    int HeartbeatMs = 5000,
    int MaxRestartsPerMinute = 5,
    int ShutdownGraceMs = 3000,
    string? ConfigDirOverride = null,
    string? RuntimeDirOverride = null,
    string? RepoRootOverride = null,
    RuntimeLaunchSpec? BrainLaunchOverride = null,
    RuntimeLaunchSpec? AvatarLaunchOverride = null);

/// <summary>
/// Single Process Owner for Capri Brain and Native Avatar Runtime.
/// Assigns all child processes to a shared Win32 Job Object with KILL_ON_JOB_CLOSE,
/// performs periodic health probes, applies bounded crash-restart backoff, and handles
/// graceful shutdown within ShutdownGraceMs.
/// </summary>
public sealed class ChildProcessSupervisor : IAsyncDisposable
{
    private readonly SupervisorOptions _options;
    private readonly Win32JobObject _job = new();
    private readonly RestartPolicy _brainPolicy;
    private readonly RestartPolicy _avatarPolicy;
    private readonly object _procLock = new();

    private Process? _brainProc;
    private Process? _avatarProc;
    private CancellationTokenSource? _loopCts;
    private Task? _monitorTask;
    private volatile bool _shuttingDown;
    private bool _disposed;

    public ManagedChildState BrainState { get; private set; } = ManagedChildState.Stopped;
    public ManagedChildState AvatarState { get; private set; } = ManagedChildState.Stopped;

    public int? BrainProcessId
    {
        get
        {
            lock (_procLock)
            {
                return _brainProc is { HasExited: false } p ? p.Id : null;
            }
        }
    }

    public int? AvatarProcessId
    {
        get
        {
            lock (_procLock)
            {
                return _avatarProc is { HasExited: false } p ? p.Id : null;
            }
        }
    }

    public event Action<ManagedChildKind, ManagedChildState, string?>? ChildStateChanged;
    public event Action<ManagedChildKind, string>? ChildFaulted;

    public ChildProcessSupervisor(SupervisorOptions options)
    {
        _options = options;
        _brainPolicy = new RestartPolicy(options.MaxRestartsPerMinute);
        _avatarPolicy = new RestartPolicy(options.MaxRestartsPerMinute);
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _shuttingDown = false;

        StartChildProcess(ManagedChildKind.Brain);
        if (_options.EnableAvatar)
        {
            StartChildProcess(ManagedChildKind.Avatar);
        }

        await WaitForBrainReadyAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);

        _loopCts = new CancellationTokenSource();
        _monitorTask = Task.Run(() => MonitorLoopAsync(_loopCts.Token));
    }

    public async Task RestartChildAsync(ManagedChildKind kind, CancellationToken ct = default)
    {
        if (_disposed || _shuttingDown)
        {
            return;
        }
        StopChildSync(kind);
        if (kind == ManagedChildKind.Brain)
        {
            _brainPolicy.Reset();
        }
        else
        {
            _avatarPolicy.Reset();
        }
        StartChildProcess(kind);
        if (kind == ManagedChildKind.Brain && BrainProcessId is not null)
        {
            await WaitForBrainReadyAsync(TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
        }
    }

    private void StartChildProcess(ManagedChildKind kind)
    {
        RuntimeLaunchSpec? spec = kind == ManagedChildKind.Brain
            ? (_options.BrainLaunchOverride ?? RuntimeLocator.ResolveBrain(_options.BrainPipeName, _options.RepoRootOverride, includeParentPid: true))
            : (_options.AvatarLaunchOverride ?? RuntimeLocator.ResolveAvatar(_options.AvatarPipeName, _options.DesktopPipeName, _options.AvatarHeadlessIpc, _options.RepoRootOverride, includeParentPid: true));

        if (spec is null)
        {
            SetState(kind, ManagedChildState.Stopped, "Executable not found");
            return;
        }

        SetState(kind, ManagedChildState.Starting, null);

        var psi = new ProcessStartInfo
        {
            FileName = spec.FileName,
            WorkingDirectory = spec.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in spec.Arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["CAPRI_BRAIN_SOCKET"] = _options.BrainPipeName;
        psi.Environment["CAPRI_AVATAR_SOCKET"] = _options.AvatarPipeName;
        psi.Environment["CAPRI_CYBERDECK_SOCKET"] = _options.DesktopPipeName;
        if (!string.IsNullOrWhiteSpace(_options.ConfigDirOverride))
        {
            psi.Environment["CAPRI_CONFIG_DIR"] = _options.ConfigDirOverride;
        }
        if (!string.IsNullOrWhiteSpace(_options.RuntimeDirOverride))
        {
            psi.Environment["CAPRI_RUNTIME_DIR"] = _options.RuntimeDirOverride;
        }

        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {kind} process '{spec.FileName}'.");

        _job.AssignProcess(proc);

        lock (_procLock)
        {
            if (kind == ManagedChildKind.Brain)
            {
                _brainProc?.Dispose();
                _brainProc = proc;
            }
            else
            {
                _avatarProc?.Dispose();
                _avatarProc = proc;
            }
        }

        SetState(kind, ManagedChildState.Running, $"PID {proc.Id}");
    }

    private void StopChildSync(ManagedChildKind kind)
    {
        Process? proc;
        lock (_procLock)
        {
            proc = kind == ManagedChildKind.Brain ? _brainProc : _avatarProc;
            if (kind == ManagedChildKind.Brain) _brainProc = null;
            else _avatarProc = null;
        }

        if (proc is not null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(1000);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private async Task WaitForBrainReadyAsync(TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            if (BrainProcessId is null)
            {
                throw new InvalidOperationException("Capri Brain exited prematurely during startup.");
            }

            try
            {
                await using var probe = new BrainIpcClient(_options.BrainPipeName);
                await probe.ConnectAsync(300, ct).ConfigureAwait(false);
                await probe.PingAsync(1000, ct).ConfigureAwait(false);
                _brainPolicy.RecordHealthy();
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                await Task.Delay(80, ct).ConfigureAwait(false);
            }
        }

        throw new TimeoutException($"Capri Brain did not become ready on '{_options.BrainPipeName}' within {timeout.TotalSeconds:F1}s.");
    }

    private async Task MonitorLoopAsync(CancellationToken ct)
    {
        int interval = Math.Clamp(_options.HeartbeatMs, 100, 30_000);
        int consecutivePingFailures = 0;

        while (!ct.IsCancellationRequested && !_shuttingDown)
        {
            try
            {
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (_shuttingDown || ct.IsCancellationRequested)
            {
                break;
            }

            // 1. Check Brain liveness + ping health
            bool brainAlive = BrainProcessId is not null;
            if (brainAlive)
            {
                try
                {
                    await using var probe = new BrainIpcClient(_options.BrainPipeName);
                    await probe.ConnectAsync(400, ct).ConfigureAwait(false);
                    await probe.PingAsync(1500, ct).ConfigureAwait(false);
                    consecutivePingFailures = 0;
                    _brainPolicy.RecordHealthy();
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    consecutivePingFailures++;
                    if (consecutivePingFailures >= 3)
                    {
                        StopChildSync(ManagedChildKind.Brain);
                        brainAlive = false;
                        consecutivePingFailures = 0;
                    }
                }
            }

            if (!brainAlive && BrainState != ManagedChildState.Faulted && !_shuttingDown)
            {
                await HandleCrashAsync(ManagedChildKind.Brain, _brainPolicy, ct).ConfigureAwait(false);
                if (BrainState == ManagedChildState.Running)
                {
                    try
                    {
                        await WaitForBrainReadyAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }

            // 2. Check Avatar process liveness
            if (_options.EnableAvatar && AvatarProcessId is null && AvatarState != ManagedChildState.Faulted && AvatarState != ManagedChildState.Stopped && !_shuttingDown)
            {
                await HandleCrashAsync(ManagedChildKind.Avatar, _avatarPolicy, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleCrashAsync(ManagedChildKind kind, RestartPolicy policy, CancellationToken ct)
    {
        var delay = policy.TryScheduleRestart(DateTimeOffset.UtcNow);
        if (delay is null)
        {
            var msg = $"{kind} exceeded {policy.MaxRestartsPerWindow} restarts in 60s.";
            SetState(kind, ManagedChildState.Faulted, msg);
            ChildFaulted?.Invoke(kind, msg);
            return;
        }

        SetState(kind, ManagedChildState.Restarting, $"Restarting in {delay.Value.TotalMilliseconds:F0} ms");
        try
        {
            await Task.Delay(delay.Value, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_shuttingDown || ct.IsCancellationRequested)
        {
            return;
        }

        StartChildProcess(kind);
    }

    private void SetState(ManagedChildKind kind, ManagedChildState state, string? detail)
    {
        if (kind == ManagedChildKind.Brain)
        {
            BrainState = state;
        }
        else
        {
            AvatarState = state;
        }
        ChildStateChanged?.Invoke(kind, state, detail);
    }

    public async Task ShutdownAsync(int? graceMs = null)
    {
        if (_shuttingDown)
        {
            return;
        }
        _shuttingDown = true;

        if (_loopCts is not null)
        {
            try
            {
                await _loopCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
            _loopCts.Dispose();
            _loopCts = null;
        }

        int grace = Math.Max(200, graceMs ?? _options.ShutdownGraceMs);

        // Send graceful shutdown commands in parallel over IPC
        var brainShutdown = Task.Run(async () =>
        {
            try
            {
                await using var cl = new BrainIpcClient(_options.BrainPipeName);
                await cl.ConnectAsync(300).ConfigureAwait(false);
                await cl.ShutdownAsync(Math.Min(grace, 1500)).ConfigureAwait(false);
            }
            catch
            {
            }
        });

        var avatarShutdown = Task.Run(async () =>
        {
            if (!_options.EnableAvatar)
            {
                return;
            }
            try
            {
                var av = new AvatarIpcClient(_options.AvatarPipeName);
                await av.SendControlAsync("quit", 200).ConfigureAwait(false);
            }
            catch
            {
            }
        });

        await Task.WhenAll(brainShutdown, avatarShutdown).ConfigureAwait(false);

        Process? bp;
        Process? ap;
        lock (_procLock)
        {
            bp = _brainProc;
            ap = _avatarProc;
        }

        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(grace);
        foreach (var p in new[] { bp, ap })
        {
            if (p is null) continue;
            var rem = deadline - DateTimeOffset.UtcNow;
            if (rem <= TimeSpan.Zero) break;
            try
            {
                using var waitCts = new CancellationTokenSource(rem);
                await p.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        if (_monitorTask is not null)
        {
            try
            {
                await _monitorTask.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            }
            catch
            {
            }
            _monitorTask = null;
        }

        // Disposing Job Object kills any remaining assigned child instantaneously
        _job.Dispose();

        lock (_procLock)
        {
            _brainProc?.Dispose();
            _brainProc = null;
            _avatarProc?.Dispose();
            _avatarProc = null;
        }

        SetState(ManagedChildKind.Brain, ManagedChildState.Stopped, null);
        SetState(ManagedChildKind.Avatar, ManagedChildState.Stopped, null);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        await ShutdownAsync().ConfigureAwait(false);
    }
}
