namespace Capri.Desktop.Core.Ipc;

public interface IDesktopHostActions
{
    void ShowMainWindow();
    void HideMainWindow();
    void ToggleMainWindow();
    void OpenQuickAsk();
    void RequestQuit();
    void TriggerLookRegion();
    void ToggleVoice();
    void OpenSettings();
    void OpenAvatarMenu(AvatarMenuSnapshot menu);
    void OnAvatarBounds(AvatarBoundsSnapshot bounds);
    void OnAvatarInteraction(AvatarInteractionEvent interaction);
    void OnAvatarFilesDropped(IReadOnlyList<string> files);
}

/// <summary>
/// Routes validated Desktop IPC commands to live WPF host actions, Avatar IPC, and Brain IPC,
/// failing closed (`Ok = false`) for unavailable runtimes or unimplemented commands.
/// </summary>
public sealed class DesktopCommandRouter
{
    private readonly IDesktopHostActions _host;
    private readonly AvatarIpcClient? _avatar;
    private readonly BrainIpcClient? _brain;

    public DesktopCommandRouter(
        IDesktopHostActions host,
        AvatarIpcClient? avatarClient,
        BrainIpcClient? brainClient)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _avatar = avatarClient;
        _brain = brainClient;
    }

    public async Task<DesktopCommandResult> HandleAsync(DesktopCommand cmd)
    {
        switch (cmd.Cmd)
        {
            case "ping":
                return new DesktopCommandResult(true);

            case "show":
            case "open_dashboard":
            case "relic":
                _host.ShowMainWindow();
                return new DesktopCommandResult(true);

            case "hide":
                _host.HideMainWindow();
                return new DesktopCommandResult(true);

            case "toggle":
                _host.ToggleMainWindow();
                return new DesktopCommandResult(true);

            case "ask":
                _host.OpenQuickAsk();
                return new DesktopCommandResult(true);

            case "quit":
                _host.RequestQuit();
                return new DesktopCommandResult(true);

            case "set_avatar_layer":
                if (_avatar is null || cmd.AvatarLayer is null)
                {
                    return new DesktopCommandResult(false, "avatar_unavailable");
                }
                return await _avatar.SendConfigSyncAsync(avatarLayer: cmd.AvatarLayer).ConfigureAwait(false)
                    ? new DesktopCommandResult(true)
                    : new DesktopCommandResult(false, "avatar_unavailable");

            case "set_mode":
                if (_avatar is null || cmd.Mode is null)
                {
                    return new DesktopCommandResult(false, "avatar_unavailable");
                }
                return await _avatar.SendConfigSyncAsync(companionMode: cmd.Mode).ConfigureAwait(false)
                    ? new DesktopCommandResult(true)
                    : new DesktopCommandResult(false, "avatar_unavailable");

            case "focus_gate":
                if (_avatar is null || cmd.Seconds is null)
                {
                    return new DesktopCommandResult(false, "avatar_unavailable");
                }
                bool isStart = cmd.Seconds.Value > 0.0;
                bool sentFocus = await _avatar.SendFocusTimerAsync(
                    isStart ? "start" : "stop",
                    seconds: isStart ? cmd.Seconds.Value : null).ConfigureAwait(false);
                return sentFocus
                    ? new DesktopCommandResult(true)
                    : new DesktopCommandResult(false, "avatar_unavailable");

            case "set_game_mode":
                if (_avatar is null)
                {
                    return new DesktopCommandResult(false, "avatar_unavailable");
                }
                return await _avatar.SendPowerSaverAsync(overrideValue: cmd.Override).ConfigureAwait(false)
                    ? new DesktopCommandResult(true)
                    : new DesktopCommandResult(false, "avatar_unavailable");

            case "voice_stop":
                if (_brain is not { IsConnected: true })
                {
                    return new DesktopCommandResult(false, "brain_unavailable");
                }
                try
                {
                    await _brain.CallAsync("voice.stop").ConfigureAwait(false);
                    return new DesktopCommandResult(true);
                }
                catch (Exception ex)
                {
                    return new DesktopCommandResult(false, ex.Message);
                }

            case "look_region":
                _host.TriggerLookRegion();
                return new DesktopCommandResult(true);

            case "voice_toggle":
                _host.ToggleVoice();
                return new DesktopCommandResult(true);

            case "open_settings":
                _host.OpenSettings();
                return new DesktopCommandResult(true);

            case "open_avatar_menu":
                if (cmd.AvatarMenu is null)
                {
                    return new DesktopCommandResult(false, "invalid_menu_payload");
                }
                _host.OpenAvatarMenu(cmd.AvatarMenu);
                return new DesktopCommandResult(true);

            case "avatar_bounds":
                if (cmd.Bounds is null)
                {
                    return new DesktopCommandResult(false, "invalid_bounds");
                }
                _host.OnAvatarBounds(cmd.Bounds);
                return new DesktopCommandResult(true);

            case "avatar_interaction":
                if (cmd.Interaction is null)
                {
                    return new DesktopCommandResult(false, "invalid_interaction");
                }
                _host.OnAvatarInteraction(cmd.Interaction);
                return new DesktopCommandResult(true);

            case "avatar_drop_files":
                if (cmd.Files is null || cmd.Files.Count == 0)
                {
                    return new DesktopCommandResult(false, "invalid_files");
                }
                _host.OnAvatarFilesDropped(cmd.Files);
                return new DesktopCommandResult(true);

            default:
                return new DesktopCommandResult(
                    false,
                    $"not_implemented: '{cmd.Cmd}' is not implemented yet in Phase 3");
        }
    }
}
