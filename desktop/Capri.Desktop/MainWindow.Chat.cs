using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Capri.Desktop.Core.Config;
using Capri.Desktop.Core.Formatting;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Layout;
using Capri.Desktop.Core.Localization;
using Capri.Desktop.Core.Supervision;
using Capri.Desktop.Native;

namespace Capri.Desktop;

public partial class MainWindow
{
    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        InputPlaceholder.Visibility = string.IsNullOrEmpty(InputBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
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
            Title = UiStrings.T("Chat.AttachDialogTitle"),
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

    private void OnInputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            try
            {
                if (System.Windows.Clipboard.ContainsImage())
                {
                    var img = System.Windows.Clipboard.GetImage();
                    if (img is not null)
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
                    return;
                }
            }
            catch
            {
            }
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
        else if (_bgSpeechActive)
        {
            try
            {
                await _brain.StopVoiceAsync().ConfigureAwait(true);
            }
            catch
            {
            }
            finally
            {
                SetBackgroundSpeechActive(false);
            }
        }
    }

    private async Task SendCurrentInputAsync()
    {
        var text = InputBox.Text.Trim();
        if ((string.IsNullOrEmpty(text) && _attachments.Count == 0)
            || _isStreamingTurn
            || _isHistoryMutationInFlight
            || _activeRequestId is not null)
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
                AppendSystemNotice(UiStrings.F("Chat.CommandError", ex.Message));
            }
            return;
        }

        await StreamChatTurnAsync(text, source: "cyberdeck", attachments: atts, previewCallback: null).ConfigureAwait(true);
    }

    public Task RunQuickAskAsync(string text, IReadOnlyList<ChatAttachment> attachments, Action<string> previewCallback) =>
        StreamChatTurnAsync(text, source: "quick_ask", attachments: attachments, previewCallback: previewCallback);

    private async Task<bool> StreamChatTurnAsync(
        string text,
        string source,
        IReadOnlyList<ChatAttachment> attachments,
        Action<string>? previewCallback)
    {
        var effectiveAttachments = attachments.Select(att =>
        {
            if (string.Equals(att.Kind, "image", StringComparison.OrdinalIgnoreCase))
            {
                var persisted = ChatImageHelper.PersistThumbnailCopy(att.Path);
                return new ChatAttachment(persisted, att.Kind);
            }
            return att;
        }).ToArray();
        var attTags = string.Join(" · ", effectiveAttachments.Select(a => $"[{(a.Kind == "image" ? "IMG" : "FILE")}: {Path.GetFileName(a.Path)}]"));
        var userLabel = effectiveAttachments.Length == 0
            ? text
            : (string.IsNullOrWhiteSpace(text) ? attTags : $"{text}\n\n{attTags}");
        var userItem = new ChatMessageItem { Role = "You", Text = userLabel };
        _messages.Add(userItem);
        var replyItem = new ChatMessageItem { Role = "Capri", Text = "" };
        _messages.Add(replyItem);
        FeedScroll.ScrollToEnd();

        var sb = new StringBuilder();
        _isStreamingTurn = true;
        _latestTurnId = null;
        _latestTurnText = string.Empty;
        SendButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        UpdateSessionControlsEnabled();

        try
        {
            var chatResp = await _brain.SendChatAsync(
                text,
                sessionId: _activeSessionId,
                source: source,
                attachments: effectiveAttachments.Length > 0 ? effectiveAttachments : null,
                onRequestIdAssigned: rid =>
                {
                    _activeRequestId = rid;
                    _latestTurnId = rid;
                },
                onEvent: ev => _ = HandleStreamEventAsync(ev, sb, userItem, replyItem, previewCallback)).ConfigureAwait(true);
            if (chatResp.Result.TryGetProperty("session_id", out var sidProp) && sidProp.ValueKind == JsonValueKind.String)
            {
                var resolvedSid = sidProp.GetString();
                if (!string.IsNullOrWhiteSpace(resolvedSid))
                {
                    _activeSessionId = resolvedSid;
                }
            }
            StampTurnMetadataFromJson(chatResp.Result, userItem, replyItem);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex)
        {
            FinalizeRunningToolCards(replyItem);
            var tag = UiStrings.F("Chat.ErrorTag", ex.Message);
            var errText = sb.Length > 0 ? $"{sb}\n{tag}" : tag;
            replyItem.Text = errText;
            previewCallback?.Invoke(errText);
            if (!string.IsNullOrEmpty(_latestTurnId))
            {
                ReplySpeechPreviewAvailable?.Invoke(_latestTurnId, errText, true);
            }
            EmitActiveChatPreview();
            return false;
        }
        finally
        {
            FinalizeRunningToolCards(replyItem);
            foreach (var att in attachments)
            {
                _tempTracker.DeleteIfTemp(att.Path);
            }
            _isStreamingTurn = false;
            _activeRequestId = null;
            SendButton.IsEnabled = true;
            CancelButton.Visibility = _bgSpeechActive ? Visibility.Visible : Visibility.Collapsed;
            UpdateSessionControlsEnabled();
            FeedScroll.ScrollToEnd();
            StreamingTurnEnded?.Invoke();
        }
    }

    private void FinalizeRunningToolCards(ChatMessageItem replyItem)
    {
        int replyIdx = _messages.IndexOf(replyItem);
        int endIdx = replyIdx >= 0 ? replyIdx - 1 : _messages.Count - 1;
        for (int i = endIdx; i >= 0; i--)
        {
            var item = _messages[i];
            if (!item.IsToolCard) break;
            if (item.IsToolRunning)
            {
                item.ApplyToolResult(item.ToolDetail);
            }
        }
    }

    private async Task HandleStreamEventAsync(
        BrainEvent ev,
        StringBuilder sb,
        ChatMessageItem userItem,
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
                    _latestTurnId = ev.RequestId;
                    _latestTurnText = current;
                    previewCallback?.Invoke(current);
                    ReplySpeechPreviewAvailable?.Invoke(ev.RequestId, current, false);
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
                    int replyIdx = _messages.IndexOf(replyItem);
                    if (string.Equals(toolDisplay.Phase, "tool_result", StringComparison.OrdinalIgnoreCase))
                    {
                        // Merge tool_result cleanly into the matching running tool pill above replyItem
                        int searchEnd = replyIdx >= 0 ? replyIdx - 1 : _messages.Count - 1;
                        ChatMessageItem? runningPill = null;
                        for (int i = searchEnd; i >= 0; i--)
                        {
                            var cand = _messages[i];
                            if (!cand.IsToolCard) break;
                            if (cand.IsToolRunning && string.Equals(cand.ToolName, toolDisplay.ToolName, StringComparison.OrdinalIgnoreCase))
                            {
                                runningPill = cand;
                                break;
                            }
                        }
                        if (runningPill is not null)
                        {
                            runningPill.ApplyToolResult(toolDisplay.Detail);
                        }
                        else
                        {
                            var donePill = ChatMessageItem.CreateToolCall(toolDisplay.ToolName, toolDisplay.Detail, running: false);
                            if (replyIdx >= 0) _messages.Insert(replyIdx, donePill);
                            else _messages.Add(donePill);
                        }
                    }
                    else
                    {
                        var startPill = ChatMessageItem.CreateToolCall(
                            toolDisplay.ToolName,
                            toolDisplay.Detail,
                            running: string.Equals(toolDisplay.Phase, "tool_start", StringComparison.OrdinalIgnoreCase));
                        if (replyIdx >= 0) _messages.Insert(replyIdx, startPill);
                        else _messages.Add(startPill);
                    }
                    FeedScroll.ScrollToEnd();
                });
                break;

            case "chat.cancelled":
                var cancelTag = UiStrings.T("Chat.CancelledTag");
                var cancelledText = sb.Length == 0 ? cancelTag : $"{sb}\n{cancelTag}";
                _latestTurnText = cancelledText;
                _isStreamingTurn = false;
                previewCallback?.Invoke(cancelledText);
                ReplySpeechPreviewAvailable?.Invoke(ev.RequestId, cancelledText, true);
                await Dispatcher.InvokeAsync(() =>
                {
                    FinalizeRunningToolCards(replyItem);
                    replyItem.Text = cancelledText;
                    StampTurnMetadataFromJson(ev.Data, userItem, replyItem);
                    EmitActiveChatPreview();
                });
                break;

            case "chat.done":
                if (ev.Data.TryGetProperty("session_id", out var doneSidProp) && doneSidProp.ValueKind == JsonValueKind.String)
                {
                    var doneSid = doneSidProp.GetString();
                    if (!string.IsNullOrWhiteSpace(doneSid))
                    {
                        await Dispatcher.InvokeAsync(() => _activeSessionId = doneSid);
                    }
                }
                await Dispatcher.InvokeAsync(() => StampTurnMetadataFromJson(ev.Data, userItem, replyItem));
                _isStreamingTurn = false;
                string? resolvedFinalText = null;
                if (ev.Data.TryGetProperty("text", out var doneText))
                {
                    var finalText = doneText.GetString() ?? "";
                    if (!string.IsNullOrEmpty(finalText))
                    {
                        resolvedFinalText = finalText;
                    }
                }
                if (!string.IsNullOrEmpty(resolvedFinalText))
                {
                    sb.Clear();
                    sb.Append(resolvedFinalText);
                    _latestTurnId = ev.RequestId;
                    _latestTurnText = resolvedFinalText;
                    previewCallback?.Invoke(resolvedFinalText);
                    ReplySpeechPreviewAvailable?.Invoke(ev.RequestId, resolvedFinalText, true);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        replyItem.Text = resolvedFinalText;
                        FeedScroll.ScrollToEnd();
                        EmitActiveChatPreview();
                    });
                }
                else
                {
                    var fallbackText = sb.ToString();
                    if (!string.IsNullOrWhiteSpace(fallbackText))
                    {
                        _latestTurnId = ev.RequestId;
                        _latestTurnText = fallbackText;
                        previewCallback?.Invoke(fallbackText);
                        ReplySpeechPreviewAvailable?.Invoke(ev.RequestId, fallbackText, true);
                    }
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!string.IsNullOrWhiteSpace(fallbackText))
                        {
                            replyItem.Text = fallbackText;
                        }
                        FeedScroll.ScrollToEnd();
                        EmitActiveChatPreview();
                    });
                }
                break;

            case "approval.request":
                var prompt = BrainEventParsers.ParseApprovalRequest(ev.Data);

                (bool approved, bool remember) = await Dispatcher.InvokeAsync(() =>
                {
                    bool isTrusted = string.Equals(PolicyBadgeText.Text?.Trim(), "TRUSTED", StringComparison.OrdinalIgnoreCase);
                    var dlg = new ApprovalDialog(prompt, isTrustedMode: isTrusted)
                    {
                        Owner = IsVisible ? this : null,
                        WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                    };
                    bool? res = dlg.ShowDialog();
                    return res == true ? (dlg.Approved, dlg.RememberForSession) : (false, false);
                });

                await _brain.RespondApprovalAsync(prompt.ApprovalId, approved, remember).ConfigureAwait(false);
                break;
        }
    }

    private void OnToggleToolExpandClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: ChatMessageItem item })
        {
            item.IsToolExpanded = !item.IsToolExpanded;
        }
    }

    private void StampTurnMetadataFromJson(JsonElement payload, ChatMessageItem userItem, ChatMessageItem replyItem)
    {
        if (payload.ValueKind != JsonValueKind.Object) return;
        string turnId = payload.TryGetProperty("turn_id", out var tidP) && tidP.ValueKind == JsonValueKind.String
            ? tidP.GetString() ?? string.Empty
            : string.Empty;
        if (string.IsNullOrEmpty(turnId)) return;

        int seq = payload.TryGetProperty("sequence", out var seqP)
            && seqP.ValueKind == JsonValueKind.Number
            && seqP.TryGetInt32(out var seqV)
            ? seqV
            : 0;

        userItem.TurnId = turnId;
        userItem.TurnSequence = seq;
        replyItem.TurnId = turnId;
        replyItem.TurnSequence = seq;

        int replyIdx = _messages.IndexOf(replyItem);
        for (int i = replyIdx - 1; i >= 0; i--)
        {
            var cand = _messages[i];
            if (!cand.IsToolCard) break;
            cand.TurnId = turnId;
            cand.TurnSequence = seq;
        }
    }

    private void ApplyTurnsFromResult(JsonElement result, string? expectedSessionId = null)
    {
        if (!string.IsNullOrEmpty(expectedSessionId)
            && !string.Equals(_activeSessionId, expectedSessionId, StringComparison.Ordinal))
        {
            return;
        }
        if (result.TryGetProperty("session", out var sObj)
            && sObj.ValueKind == JsonValueKind.Object
            && sObj.TryGetProperty("id", out var sidP)
            && sidP.ValueKind == JsonValueKind.String
            && !string.Equals(sidP.GetString(), _activeSessionId, StringComparison.Ordinal))
        {
            return;
        }

        _messages.Clear();
        string lastCapriText = string.Empty;
        string lastTurnId = string.Empty;
        foreach (var entry in BrainEventParsers.ParseSessionTurns(result))
        {
            _messages.Add(ChatMessageItem.CreateFromFeedEntry(entry));
            if (string.Equals(entry.Role, "Capri", StringComparison.Ordinal) && !string.IsNullOrEmpty(entry.Text))
            {
                lastCapriText = entry.Text;
                lastTurnId = entry.TurnId;
            }
        }
        _latestTurnText = lastCapriText;
        _latestTurnId = string.IsNullOrEmpty(lastTurnId) ? null : lastTurnId;
        FeedScroll.ScrollToEnd();
        EmitActiveChatPreview();
    }

    private static readonly Geometry MsgCopyIconGeometry = Geometry.Parse("M 4 4 H 10 V 10 H 4 Z M 2 7 V 2 H 7");
    private static readonly Geometry MsgCheckIconGeometry = Geometry.Parse("M 2 6.5 L 5 9.5 L 10.5 3");
    private static readonly SolidColorBrush MsgCopiedIconBrush = new(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0));

    private async void OnCopyMessageClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } btn || string.IsNullOrEmpty(item.Text))
        {
            return;
        }
        try
        {
            System.Windows.Clipboard.SetText(item.Text);
            if (btn.Content is System.Windows.Shapes.Path path)
            {
                path.Data = MsgCheckIconGeometry;
                path.Stroke = MsgCopiedIconBrush;
                btn.ToolTip = UiStrings.T("Chat.MsgCopied");
                await Task.Delay(1200).ConfigureAwait(true);
                path.Data = MsgCopyIconGeometry;
                path.SetBinding(
                    System.Windows.Shapes.Shape.StrokeProperty,
                    new System.Windows.Data.Binding("Foreground")
                    {
                        RelativeSource = new System.Windows.Data.RelativeSource(
                            System.Windows.Data.RelativeSourceMode.FindAncestor,
                            typeof(System.Windows.Controls.Button),
                            1),
                    });
                btn.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.Chat.MsgCopy");
            }
            else
            {
                btn.ToolTip = UiStrings.T("Chat.MsgCopied");
                await Task.Delay(1200).ConfigureAwait(true);
                btn.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.Chat.MsgCopy");
            }
        }
        catch
        {
            // Ignore clipboard contention
        }
    }

    private void OnEditMessageClick(object sender, RoutedEventArgs e)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null) return;
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        foreach (var msg in _messages)
        {
            if (!ReferenceEquals(msg, item) && msg.IsEditing)
            {
                msg.IsEditing = false;
            }
        }
        item.EditDraft = ChatImageHelper.SplitUserTextAndMediaAttachments(item.Text).CleanPrompt;
        item.IsEditing = true;
    }

    private void OnCancelEditClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: ChatMessageItem item })
        {
            item.IsEditing = false;
        }
    }

    private async void OnInlineEditKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox { Tag: ChatMessageItem item }) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            item.IsEditing = false;
        }
        else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            await CommitEditAndResendAsync(item).ConfigureAwait(true);
        }
    }

    private async void OnSaveEditClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: ChatMessageItem item })
        {
            await CommitEditAndResendAsync(item).ConfigureAwait(true);
        }
    }

    private async Task CommitEditAndResendAsync(ChatMessageItem item, string source = "cyberdeck", Action<string>? previewCallback = null)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null || string.IsNullOrEmpty(_activeSessionId) || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        var newText = (item.EditDraft ?? string.Empty).Trim();
        var (_, preservedAtts) = ChatImageHelper.SplitUserTextAndMediaAttachments(item.Text);
        if (string.IsNullOrEmpty(newText) && preservedAtts.Count == 0)
        {
            item.IsEditing = false;
            return;
        }
        var targetSessionId = _activeSessionId;
        item.IsEditing = false;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        bool rewoundOk = false;
        try
        {
            var resp = await _brain.RewindSessionAsync(targetSessionId, item.TurnId, inclusive: true).ConfigureAwait(true);
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            if (!string.Equals(_activeSessionId, targetSessionId, StringComparison.Ordinal))
            {
                return;
            }
            rewoundOk = true;
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
        if (rewoundOk)
        {
            bool ok = await StreamChatTurnAsync(newText, source: source, attachments: preservedAtts, previewCallback: previewCallback).ConfigureAwait(true);
            if (!ok && string.Equals(source, "cyberdeck", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(InputBox.Text) && !string.IsNullOrEmpty(newText))
            {
                InputBox.Text = newText;
            }
        }
    }

    private async void OnRegenerateMessageClick(object sender, RoutedEventArgs e)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null || string.IsNullOrEmpty(_activeSessionId))
        {
            return;
        }
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        string cleanPrompt = string.Empty;
        IReadOnlyList<ChatAttachment> resolvedAtts = Array.Empty<ChatAttachment>();
        bool shouldResend = false;
        try
        {
            var resp = await _brain.RewindSessionAsync(targetSessionId, item.TurnId, inclusive: true).ConfigureAwait(true);
            var targetPrompt = resp.Result.TryGetProperty("target_user_text", out var up) && up.ValueKind == JsonValueKind.String
                ? (up.GetString() ?? string.Empty).Trim()
                : string.Empty;
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            if (!string.Equals(_activeSessionId, targetSessionId, StringComparison.Ordinal))
            {
                return;
            }
            (cleanPrompt, resolvedAtts) = ChatImageHelper.SplitUserTextAndMediaAttachments(targetPrompt);
            if (string.IsNullOrEmpty(cleanPrompt) && resolvedAtts.Count == 0)
            {
                AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", "empty prompt"));
                return;
            }
            shouldResend = true;
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
        if (shouldResend)
        {
            bool ok = await StreamChatTurnAsync(cleanPrompt, source: "cyberdeck", attachments: resolvedAtts, previewCallback: null).ConfigureAwait(true);
            if (!ok && string.IsNullOrWhiteSpace(InputBox.Text) && !string.IsNullOrEmpty(cleanPrompt))
            {
                InputBox.Text = cleanPrompt;
            }
        }
    }

    private async void OnRewindMessageClick(object sender, RoutedEventArgs e)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null || string.IsNullOrEmpty(_activeSessionId))
        {
            return;
        }
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        try
        {
            var resp = await _brain.RewindSessionAsync(targetSessionId, item.TurnId, inclusive: false).ConfigureAwait(true);
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
    }

    private async void OnDeleteMessageClick(object sender, RoutedEventArgs e)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null || string.IsNullOrEmpty(_activeSessionId))
        {
            return;
        }
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        try
        {
            var resp = await _brain.DeleteTurnAsync(targetSessionId, item.TurnId).ConfigureAwait(true);
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
    }

    public async Task EditTurnFromHudAsync(string turnId, string newText, Action<string>? previewCallback = null)
    {
        if (string.IsNullOrWhiteSpace(turnId)) return;
        var item = _messages.FirstOrDefault(m =>
            string.Equals(m.Role, "You", StringComparison.Ordinal)
            && string.Equals(m.TurnId, turnId, StringComparison.Ordinal));
        if (item is null) return;
        item.EditDraft = newText;
        await CommitEditAndResendAsync(item, source: "quick_ask", previewCallback: previewCallback).ConfigureAwait(true);
    }

    public async Task RegenerateTurnFromHudAsync(string turnId, Action<string>? previewCallback = null)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null
            || string.IsNullOrEmpty(_activeSessionId) || string.IsNullOrWhiteSpace(turnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        string cleanPrompt = string.Empty;
        IReadOnlyList<ChatAttachment> resolvedAtts = Array.Empty<ChatAttachment>();
        bool shouldResend = false;
        try
        {
            var resp = await _brain.RewindSessionAsync(targetSessionId, turnId, inclusive: true).ConfigureAwait(true);
            var targetPrompt = resp.Result.TryGetProperty("target_user_text", out var up) && up.ValueKind == JsonValueKind.String
                ? (up.GetString() ?? string.Empty).Trim()
                : string.Empty;
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            if (!string.Equals(_activeSessionId, targetSessionId, StringComparison.Ordinal))
            {
                return;
            }
            (cleanPrompt, resolvedAtts) = ChatImageHelper.SplitUserTextAndMediaAttachments(targetPrompt);
            if (string.IsNullOrEmpty(cleanPrompt) && resolvedAtts.Count == 0)
            {
                AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", "empty prompt"));
                return;
            }
            shouldResend = true;
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
        if (shouldResend)
        {
            await StreamChatTurnAsync(cleanPrompt, source: "quick_ask", attachments: resolvedAtts, previewCallback: previewCallback).ConfigureAwait(true);
        }
    }

    public async Task RewindTurnFromHudAsync(string turnId)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null
            || string.IsNullOrEmpty(_activeSessionId) || string.IsNullOrWhiteSpace(turnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        try
        {
            var resp = await _brain.RewindSessionAsync(targetSessionId, turnId, inclusive: false).ConfigureAwait(true);
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
    }

    public async Task DeleteTurnFromHudAsync(string turnId)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null
            || string.IsNullOrEmpty(_activeSessionId) || string.IsNullOrWhiteSpace(turnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        try
        {
            var resp = await _brain.DeleteTurnAsync(targetSessionId, turnId).ConfigureAwait(true);
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
    }
}
