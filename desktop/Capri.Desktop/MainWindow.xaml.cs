using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Capri.Desktop.Core.Config;
using Capri.Desktop.Core.Formatting;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Supervision;
using Capri.Desktop.Native;

namespace Capri.Desktop;

public sealed class ChatBlockViewModel
{
    public MarkdownBlockKind Kind { get; init; }
    public string Content { get; init; } = string.Empty;
    public string LanguageLabel { get; init; } = "code";
    public double FontSize => Kind == MarkdownBlockKind.Heading ? 15.0 : 13.5;
    public FontWeight FontWeight => Kind == MarkdownBlockKind.Heading ? FontWeights.SemiBold : FontWeights.Normal;
    public Visibility TextVisibility => Kind == MarkdownBlockKind.CodeBlock ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CodeVisibility => Kind == MarkdownBlockKind.CodeBlock ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class ChatMessageItem : INotifyPropertyChanged
{
    private string _text = string.Empty;
    private IReadOnlyList<ChatBlockViewModel> _blocks = Array.Empty<ChatBlockViewModel>();

    public string Role { get; init; } = "Capri";

    public string Text
    {
        get => _text;
        set
        {
            if (_text != value)
            {
                _text = value;
                _blocks = BuildBlocks(value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(Blocks));
            }
        }
    }

    public IReadOnlyList<ChatBlockViewModel> Blocks => _blocks;

    private static IReadOnlyList<ChatBlockViewModel> BuildBlocks(string markdown)
    {
        var parsed = MarkdownBlockParser.Parse(markdown);
        if (parsed.Count == 0 && !string.IsNullOrEmpty(markdown))
        {
            return new[] { new ChatBlockViewModel { Kind = MarkdownBlockKind.Paragraph, Content = markdown } };
        }
        return parsed.Select(b => new ChatBlockViewModel
        {
            Kind = b.Kind,
            Content = b.Content,
            LanguageLabel = string.IsNullOrWhiteSpace(b.Language) ? "code" : b.Language!,
        }).ToArray();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record SessionSummaryItem(string Id, string Title);

public sealed record ComposerAttachmentItem(string Label, string FullPath, string Kind);

public partial class MainWindow : Window
{
    private const int MaxAttachments = 6;

    private readonly DesktopSidecarConfig _sidecar;
    private readonly BrainIpcClient _brain;
    private readonly AvatarIpcClient _avatar;
    private readonly TempAttachmentTracker _tempTracker;
    private readonly ObservableCollection<ChatMessageItem> _messages = new();
    private readonly ObservableCollection<SessionSummaryItem> _sessions = new();
    private readonly ObservableCollection<ComposerAttachmentItem> _attachments = new();

    private string? _activeSessionId;
    private string? _activeRequestId;
    private bool _voiceActive;
    private bool _realClose;
    private bool _initialized;

    public event Action? RestartRequested;
    public event Action? OpenDashboardRequested;
    public event Action? OpenSettingsRequested;
    public event Action? SnipRequested;

    public MainWindow(
        DesktopSidecarConfig sidecar,
        BrainIpcClient brain,
        AvatarIpcClient avatar,
        TempAttachmentTracker? tempTracker = null)
    {
        _sidecar = sidecar;
        _brain = brain;
        _avatar = avatar;
        _tempTracker = tempTracker ?? new TempAttachmentTracker();

        InitializeComponent();

        if (_sidecar.WindowWidth >= 800) Width = _sidecar.WindowWidth;
        if (_sidecar.WindowHeight >= 540) Height = _sidecar.WindowHeight;
        if (_sidecar.WindowLeft is { } l && _sidecar.WindowTop is { } t)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l;
            Top = t;
        }

        MessagesControl.ItemsSource = _messages;
        SessionListBox.ItemsSource = _sessions;
        AttachmentStrip.ItemsSource = _attachments;
    }

    public void PrepareForRealClose() => _realClose = true;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Win32Backdrop.ApplyDarkMica(this, _sidecar.ThemeBackdrop);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _sidecar.WindowWidth = Width;
        _sidecar.WindowHeight = Height;
        _sidecar.WindowLeft = Left;
        _sidecar.WindowTop = Top;
        DesktopSidecarStore.Save(_sidecar);

        if (!_realClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    public void UpdateChildStatus(ManagedChildKind kind, ManagedChildState state, string? detail)
    {
        var label = string.IsNullOrWhiteSpace(detail) ? $"{kind}: {state}" : $"{kind}: {state} ({detail})";
        if (kind == ManagedChildKind.Brain)
        {
            BrainStatusText.Text = label;
        }
        else
        {
            AvatarStatusText.Text = label;
        }
    }

    public void AppendSystemNotice(string text)
    {
        _messages.Add(new ChatMessageItem { Role = "System", Text = text });
        FeedScroll.ScrollToEnd();
    }

    public void AttachFilePath(string filePath, string? kindOverride = null, bool isTemp = false)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }
        if (_attachments.Count >= MaxAttachments ||
            _attachments.Any(a => string.Equals(a.FullPath, filePath, StringComparison.OrdinalIgnoreCase)))
        {
            if (isTemp)
            {
                _tempTracker.DiscardTempFile(filePath);
            }
            return;
        }

        if (isTemp)
        {
            _tempTracker.RegisterTempFile(filePath);
        }

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var kind = kindOverride ?? (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" ? "image" : "file");
        var prefix = kind == "image" ? "IMG" : "FILE";
        _attachments.Add(new ComposerAttachmentItem($"{prefix}: {Path.GetFileName(filePath)}", filePath, kind));
    }

    public async Task InitializeAfterBrainReadyAsync()
    {
        try
        {
            var cfgResp = await _brain.GetConfigAsync().ConfigureAwait(true);
            if (cfgResp.Result.TryGetProperty("config", out var cfgObj))
            {
                var snap = ConfigPatchBuilder.FromBrainConfig(cfgObj);
                PolicyBadgeText.Text = $"Policy: {snap.ToolPolicy.ToUpperInvariant()}";
                SelectLayerCombo(snap.AvatarLayer);
            }

            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            _initialized = true;
        }
        catch (Exception ex)
        {
            AppendSystemNotice($"Failed to load Brain state: {ex.Message}");
        }
    }

    private void SelectLayerCombo(string layer)
    {
        foreach (var item in LayerCombo.Items)
        {
            if (item is ComboBoxItem cbi &&
                string.Equals(cbi.Content?.ToString(), layer, StringComparison.OrdinalIgnoreCase))
            {
                LayerCombo.SelectedItem = cbi;
                return;
            }
        }
    }

    private async Task RefreshSessionsAsync(string? query = null)
    {
        var resp = await _brain.ListSessionsAsync(40, string.IsNullOrWhiteSpace(query) ? null : query).ConfigureAwait(true);
        _sessions.Clear();
        if (resp.Result.TryGetProperty("sessions", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idP) ? idP.GetString() ?? "" : "";
                var title = item.TryGetProperty("title", out var tP) ? tP.GetString() ?? "Chat" : "Chat";
                if (!string.IsNullOrEmpty(id))
                {
                    _sessions.Add(new SessionSummaryItem(id, title));
                }
            }
        }
    }

    private async void OnSessionSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!_initialized) return;
        try
        {
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch
        {
        }
    }

    private async void OnSessionSelected(object sender, SelectionChangedEventArgs e)
    {
        if (SessionListBox.SelectedItem is not SessionSummaryItem sel) return;
        try
        {
            var resp = await _brain.LoadSessionAsync(sel.Id).ConfigureAwait(true);
            _activeSessionId = sel.Id;
            _messages.Clear();
            foreach (var entry in BrainEventParsers.ParseSessionTurns(resp.Result))
            {
                _messages.Add(new ChatMessageItem
                {
                    Role = entry.Role,
                    Text = entry.Text,
                });
            }
            FeedScroll.ScrollToEnd();
        }
        catch (Exception ex)
        {
            AppendSystemNotice($"Session load failed: {ex.Message}");
        }
    }

    private async void OnDeleteSessionClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not System.Windows.Controls.Button { Tag: string sid }) return;
        try
        {
            await _brain.DeleteSessionAsync(sid).ConfigureAwait(true);
            if (_activeSessionId == sid)
            {
                _activeSessionId = null;
                _messages.Clear();
            }
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppendSystemNotice($"Session delete failed: {ex.Message}");
        }
    }

    private async void OnNewChatClick(object sender, RoutedEventArgs e) => await CreateNewSessionAsync().ConfigureAwait(true);

    private async Task CreateNewSessionAsync()
    {
        try
        {
            var resp = await _brain.CreateSessionAsync("New chat").ConfigureAwait(true);
            if (resp.Result.TryGetProperty("session", out var sObj) &&
                sObj.TryGetProperty("id", out var idP))
            {
                _activeSessionId = idP.GetString();
                _messages.Clear();
                await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice($"Create session failed: {ex.Message}");
        }
    }

    private async void OnLayerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || LayerCombo.SelectedItem is not ComboBoxItem item) return;
        var layer = item.Content?.ToString();
        if (!string.IsNullOrWhiteSpace(layer))
        {
            await _avatar.SendConfigSyncAsync(avatarLayer: layer).ConfigureAwait(true);
        }
    }

    private void OnDashboardClick(object sender, RoutedEventArgs e) => OpenDashboardRequested?.Invoke();

    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettingsRequested?.Invoke();

    private void OnRestartBrainClick(object sender, RoutedEventArgs e) => RestartRequested?.Invoke();

    private void OnDoctorClick(object sender, RoutedEventArgs e) => _ = RunDoctorFromHostAsync();

    public async Task RunDoctorFromHostAsync()
    {
        try
        {
            var doc = await _brain.RunDoctorAsync().ConfigureAwait(true);
            var md = doc.Result.TryGetProperty("markdown", out var mdP) ? mdP.GetString() ?? "OK" : "OK";
            AppendSystemNotice(md);
        }
        catch (Exception ex)
        {
            AppendSystemNotice($"Doctor failed: {ex.Message}");
        }
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (e.Key == Key.N)
            {
                e.Handled = true;
                _ = CreateNewSessionAsync();
            }
            else if (e.Key == Key.K)
            {
                e.Handled = true;
                SessionSearchBox.Focus();
                SessionSearchBox.SelectAll();
            }
        }
    }

    private void OnWindowDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnWindowDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files)
            {
                AttachFilePath(f);
            }
            e.Handled = true;
        }
    }

    private void OnCopyCodeClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string code })
        {
            System.Windows.Clipboard.SetText(code);
        }
    }

    private void OnRemoveAttachmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string fullPath }) return;
        var found = _attachments.FirstOrDefault(a => a.FullPath == fullPath);
        if (found is not null)
        {
            _attachments.Remove(found);
            _tempTracker.DeleteIfTemp(fullPath);
        }
    }

    private void OnAttachClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Attach files or images",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) == true)
        {
            foreach (var file in dlg.FileNames)
            {
                AttachFilePath(file);
            }
        }
    }

    private void OnSnipClick(object sender, RoutedEventArgs e) => SnipRequested?.Invoke();

    private void OnMicClick(object sender, RoutedEventArgs e) => _ = ToggleVoiceAsync();

    public async Task ToggleVoiceAsync()
    {
        if (_voiceActive)
        {
            try
            {
                await _brain.StopVoiceAsync().ConfigureAwait(true);
            }
            catch
            {
            }
            return;
        }

        _voiceActive = true;
        MicButton.Content = "Listening...";
        try
        {
            var resp = await _brain.StartVoiceAsync(
                mode: "ptt",
                onEvent: ev =>
                {
                    if (ev.EventType == "voice.state" &&
                        ev.Data.TryGetProperty("state", out var stP))
                    {
                        var st = stP.GetString() ?? "listening";
                        Dispatcher.InvokeAsync(() =>
                        {
                            MicButton.Content = st switch
                            {
                                "transcribing" => "STT...",
                                "listening" => "Stop Mic",
                                _ => "Mic",
                            };
                        });
                    }
                }).ConfigureAwait(true);

            var text = resp.Result.TryGetProperty("text", out var tP) ? tP.GetString()?.Trim() ?? "" : "";
            if (!string.IsNullOrEmpty(text))
            {
                InputBox.Text = string.IsNullOrWhiteSpace(InputBox.Text) ? text : $"{InputBox.Text} {text}";
                InputBox.CaretIndex = InputBox.Text.Length;
                InputBox.Focus();
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice($"Voice capture failed: {ex.Message}");
        }
        finally
        {
            _voiceActive = false;
            MicButton.Content = "Mic";
        }
    }

    public async Task<string?> CaptureVoiceOnceAsync()
    {
        try
        {
            var resp = await _brain.StartVoiceAsync(mode: "ptt").ConfigureAwait(true);
            return resp.Result.TryGetProperty("text", out var tP) ? tP.GetString()?.Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    private void OnInputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && System.Windows.Clipboard.ContainsImage())
        {
            var img = System.Windows.Clipboard.GetImage();
            if (img is not null)
            {
                try
                {
                    var dir = Path.Combine(Path.GetTempPath(), "capri_clipboard");
                    Directory.CreateDirectory(dir);
                    var path = Path.Combine(dir, $"clipboard_{Guid.NewGuid():N}.png");
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(img));
                    using (var fs = File.Create(path))
                    {
                        encoder.Save(fs);
                    }
                    AttachFilePath(path, "image", isTemp: true);
                    e.Handled = true;
                }
                catch
                {
                }
            }
            return;
        }

        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SendCurrentInputAsync();
        }
    }

    private void OnSendClick(object sender, RoutedEventArgs e) => _ = SendCurrentInputAsync();

    private void OnCancelClick(object sender, RoutedEventArgs e) => _ = CancelActiveTurnAsync();

    public async Task CancelActiveTurnAsync()
    {
        var target = _activeRequestId;
        if (!string.IsNullOrEmpty(target))
        {
            try
            {
                await _brain.CancelChatAsync(target).ConfigureAwait(true);
            }
            catch
            {
            }
        }
    }

    private async Task SendCurrentInputAsync()
    {
        var text = InputBox.Text.Trim();
        if ((string.IsNullOrEmpty(text) && _attachments.Count == 0) || _activeRequestId is not null)
        {
            return;
        }

        var atts = _attachments.Select(a => new ChatAttachment(a.FullPath, a.Kind)).ToArray();
        _attachments.Clear();
        InputBox.Clear();

        if (text.StartsWith("/", StringComparison.Ordinal) && atts.Length == 0)
        {
            _messages.Add(new ChatMessageItem { Role = "You", Text = text });
            try
            {
                var cmdRes = await _brain.RunCommandAsync(text, _activeSessionId).ConfigureAwait(true);
                var output = cmdRes.Result.TryGetProperty("output", out var outP) ? outP.GetString() ?? "OK" : "OK";
                AppendSystemNotice(output);
                await InitializeAfterBrainReadyAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppendSystemNotice($"Command failed: {ex.Message}");
            }
            return;
        }

        var prompt = string.IsNullOrEmpty(text) ? "Проанализируй прикреплённые материалы." : text;
        await StreamChatTurnAsync(prompt, source: "cyberdeck", attachments: atts, previewCallback: null).ConfigureAwait(true);
    }

    public Task RunQuickAskAsync(string text, IReadOnlyList<ChatAttachment> attachments, Action<string> previewCallback) =>
        StreamChatTurnAsync(text, source: "quick_ask", attachments: attachments, previewCallback: previewCallback);

    private async Task StreamChatTurnAsync(
        string text,
        string source,
        IReadOnlyList<ChatAttachment> attachments,
        Action<string>? previewCallback)
    {
        var userLabel = attachments.Count == 0
            ? text
            : $"{text}\n\n" + string.Join(" · ", attachments.Select(a => $"[{(a.Kind == "image" ? "IMG" : "FILE")}: {Path.GetFileName(a.Path)}]"));
        _messages.Add(new ChatMessageItem { Role = "You", Text = userLabel });
        var replyItem = new ChatMessageItem { Role = "Capri", Text = "" };
        _messages.Add(replyItem);
        FeedScroll.ScrollToEnd();

        var sb = new StringBuilder();
        SendButton.IsEnabled = false;
        CancelButton.IsEnabled = true;

        try
        {
            await _brain.SendChatAsync(
                text,
                sessionId: _activeSessionId,
                source: source,
                attachments: attachments.Count > 0 ? attachments : null,
                onRequestIdAssigned: rid => _activeRequestId = rid,
                onEvent: ev => _ = HandleStreamEventAsync(ev, sb, replyItem, previewCallback)).ConfigureAwait(true);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            replyItem.Text = sb.Length > 0 ? $"{sb}\n[Error: {ex.Message}]" : $"[Error: {ex.Message}]";
        }
        finally
        {
            foreach (var att in attachments)
            {
                _tempTracker.DeleteIfTemp(att.Path);
            }
            _activeRequestId = null;
            SendButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            FeedScroll.ScrollToEnd();
        }
    }

    private async Task HandleStreamEventAsync(
        BrainEvent ev,
        StringBuilder sb,
        ChatMessageItem replyItem,
        Action<string>? previewCallback)
    {
        switch (ev.EventType)
        {
            case "chat.delta":
                if (ev.Data.TryGetProperty("text", out var dText))
                {
                    var chunk = dText.GetString() ?? "";
                    sb.Append(chunk);
                    var current = sb.ToString();
                    previewCallback?.Invoke(current);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        replyItem.Text = current;
                        FeedScroll.ScrollToEnd();
                    });
                }
                break;

            case "chat.tool_call":
                var toolDisplay = BrainEventParsers.ParseToolCallEvent(ev.Data);
                await Dispatcher.InvokeAsync(() =>
                {
                    _messages.Add(new ChatMessageItem { Role = "Tool", Text = toolDisplay.DisplayText });
                    FeedScroll.ScrollToEnd();
                });
                break;

            case "chat.cancelled":
                await Dispatcher.InvokeAsync(() =>
                {
                    if (sb.Length == 0) replyItem.Text = "[Cancelled]";
                    else replyItem.Text = $"{sb}\n[Cancelled]";
                });
                break;

            case "approval.request":
                var prompt = BrainEventParsers.ParseApprovalRequest(ev.Data);

                (bool approved, bool remember) = await Dispatcher.InvokeAsync(() =>
                {
                    var dlg = new ApprovalDialog(prompt)
                    {
                        Owner = IsVisible ? this : null,
                    };
                    bool? res = dlg.ShowDialog();
                    return res == true ? (dlg.Approved, dlg.RememberForSession) : (false, false);
                });

                await _brain.RespondApprovalAsync(prompt.ApprovalId, approved, remember).ConfigureAwait(false);
                break;
        }
    }
}
