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
    private async Task RefreshSessionsAsync(string? query = null)
    {
        var resp = await _brain.ListSessionsAsync(40, string.IsNullOrWhiteSpace(query) ? null : query).ConfigureAwait(true);
        _suppressSessionSelection = true;
        try
        {
            _sessions.Clear();
            if (resp.Result.TryGetProperty("sessions", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var id = item.TryGetProperty("id", out var idP) ? idP.GetString() ?? "" : "";
                    var title = item.TryGetProperty("title", out var tP)
                        ? tP.GetString() ?? UiStrings.T("Chat.DefaultSessionTitle")
                        : UiStrings.T("Chat.DefaultSessionTitle");
                    int turnCount = item.TryGetProperty("turn_count", out var tcP)
                        && tcP.ValueKind == JsonValueKind.Number
                        && tcP.TryGetInt32(out var tcV)
                        ? tcV
                        : 0;
                    if (!string.IsNullOrEmpty(id))
                    {
                        _sessions.Add(new SessionSummaryItem(id, title, turnCount));
                    }
                }
            }
            if (!string.IsNullOrEmpty(_activeSessionId))
            {
                var match = _sessions.FirstOrDefault(s => s.Id == _activeSessionId);
                SessionListBox.SelectedItem = match;
            }
        }
        finally
        {
            _suppressSessionSelection = false;
        }
    }

    private async void OnSessionSearchChanged(object sender, TextChangedEventArgs e)
    {
        SessionSearchPlaceholder.Visibility = string.IsNullOrEmpty(SessionSearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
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
        if (_suppressSessionSelection || SessionListBox.SelectedItem is not SessionSummaryItem sel) return;
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null)
        {
            _suppressSessionSelection = true;
            try
            {
                SessionListBox.SelectedItem = _sessions.FirstOrDefault(s => s.Id == _activeSessionId);
            }
            finally
            {
                _suppressSessionSelection = false;
            }
            return;
        }
        try
        {
            var resp = await _brain.LoadSessionAsync(sel.Id).ConfigureAwait(true);
            _activeSessionId = sel.Id;
            _messages.Clear();
            foreach (var entry in BrainEventParsers.ParseSessionTurns(resp.Result))
            {
                _messages.Add(ChatMessageItem.CreateFromFeedEntry(entry));
            }
            FeedScroll.ScrollToEnd();
            EmitActiveChatPreview();
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.LoadSessionError", ex.Message));
        }
    }

    private bool _isSessionRenameInFlight;

    private void BeginSessionRename(SessionSummaryItem item)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null) return;
        foreach (var other in _sessions)
        {
            if (!ReferenceEquals(other, item) && other.IsRenaming)
            {
                var otherDraft = (other.DraftTitle ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(otherDraft) && !string.Equals(otherDraft, other.Title, StringComparison.Ordinal))
                {
                    _ = CommitSessionRenameAsync(other);
                    return;
                }
                other.IsRenaming = false;
            }
        }
        item.DraftTitle = item.Title;
        item.IsRenaming = true;
    }

    private void OnRenameSessionClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not System.Windows.Controls.Button { Tag: string sid }) return;
        var item = _sessions.FirstOrDefault(s => s.Id == sid);
        if (item is not null) BeginSessionRename(item);
    }

    private void OnSessionTitleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        if (sender is FrameworkElement { DataContext: SessionSummaryItem item })
        {
            e.Handled = true;
            BeginSessionRename(item);
        }
    }

    private void OnSessionRenameBoxVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox tb && tb.IsVisible)
        {
            Dispatcher.BeginInvoke(() =>
            {
                tb.Focus();
                tb.SelectAll();
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private async void OnSessionRenameBoxKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox { DataContext: SessionSummaryItem item }) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            item.IsRenaming = false;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await CommitSessionRenameAsync(item).ConfigureAwait(true);
        }
    }

    private async void OnSessionRenameBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox { DataContext: SessionSummaryItem item }) return;
        if (!item.IsRenaming) return;
        await CommitSessionRenameAsync(item).ConfigureAwait(true);
    }

    private async Task CommitSessionRenameAsync(SessionSummaryItem item)
    {
        if (!item.IsRenaming) return;
        if (_isSessionRenameInFlight) return;
        var newTitle = string.Join(" ", (item.DraftTitle ?? string.Empty).Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();

        if (string.IsNullOrWhiteSpace(newTitle) || string.Equals(newTitle, item.Title, StringComparison.Ordinal))
        {
            item.IsRenaming = false;
            return;
        }
        if (newTitle.Length > 80) newTitle = newTitle[..80].Trim();
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null)
        {
            AppendSystemNotice(UiStrings.F("Chat.RenameSessionError", "busy"));
            return;
        }

        item.IsRenaming = false;
        _isSessionRenameInFlight = true;
        try
        {
            var resp = await _brain.RenameSessionAsync(item.Id, newTitle).ConfigureAwait(true);
            var serverTitle = resp.Result.TryGetProperty("title", out var tEl) && tEl.ValueKind == JsonValueKind.String
                ? tEl.GetString()
                : newTitle;
            item.Title = string.IsNullOrWhiteSpace(serverTitle) ? newTitle : serverTitle;
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.RenameSessionError", ex.Message));
        }
        finally
        {
            _isSessionRenameInFlight = false;
        }
    }

    private async void OnDeleteSessionClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null) return;
        if (sender is not System.Windows.Controls.Button { Tag: string sid }) return;
        try
        {
            var resp = await _brain.DeleteSessionAsync(sid).ConfigureAwait(true);
            string? nextSid = resp.Result.TryGetProperty("next_session_id", out var nextProp) && nextProp.ValueKind == JsonValueKind.String
                ? nextProp.GetString()
                : null;

            bool deletedActiveOrImplicit = string.Equals(_activeSessionId, sid, StringComparison.Ordinal)
                || string.IsNullOrEmpty(_activeSessionId);

            if (deletedActiveOrImplicit)
            {
                _activeSessionId = null;
                _messages.Clear();
            }

            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);

            if (_sessions.Count == 0)
            {
                _activeSessionId = null;
                _messages.Clear();
                _latestTurnId = null;
                _latestTurnText = string.Empty;
                EmitActiveChatPreview();
            }
            else if (deletedActiveOrImplicit)
            {
                var target = !string.IsNullOrEmpty(nextSid)
                    ? _sessions.FirstOrDefault(s => s.Id == nextSid) ?? _sessions[0]
                    : _sessions[0];
                SessionListBox.SelectedItem = target;
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.DeleteSessionError", ex.Message));
        }
    }

    private async void OnNewChatClick(object sender, RoutedEventArgs e) => await CreateNewSessionAsync().ConfigureAwait(true);

    private async Task CreateNewSessionAsync()
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null) return;
        // Reuse the current empty chat or an existing empty draft instead of spawning infinite empty chats
        if (!string.IsNullOrEmpty(_activeSessionId) && _messages.Count == 0)
        {
            SelectSection(CyberdeckSection.Chat);
            InputBox.Focus();
            return;
        }
        var existingEmpty = _sessions.FirstOrDefault(s => s.TurnCount == 0);
        if (existingEmpty is not null)
        {
            SelectSection(CyberdeckSection.Chat);
            SessionListBox.SelectedItem = existingEmpty;
            InputBox.Focus();
            return;
        }
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        try
        {
            var resp = await _brain.CreateSessionAsync(UiStrings.T("Chat.NewSessionTitle")).ConfigureAwait(true);
            if (resp.Result.TryGetProperty("session", out var sObj) &&
                sObj.TryGetProperty("id", out var idP))
            {
                _activeSessionId = idP.GetString();
                _messages.Clear();
                _latestTurnId = null;
                _latestTurnText = string.Empty;
                EmitActiveChatPreview();
                await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
                InputBox.Focus();
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.CreateSessionError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
    }

    private void OnStarterPromptClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag } || string.IsNullOrWhiteSpace(tag))
        {
            return;
        }
        var prompt = tag switch
        {
            "starter1" => UiStrings.T("Chat.Starter1Prompt"),
            "starter2" => UiStrings.T("Chat.Starter2Prompt"),
            _ => tag,
        };
        InputBox.Text = prompt;
        _ = SendCurrentInputAsync();
    }

    public async Task StartNewSessionFromHudAsync()
    {
        if (!_brain.IsConnected) return;
        await CreateNewSessionAsync().ConfigureAwait(true);
    }

    public async Task<IReadOnlyList<MicroHudSessionEntry>> GetHudSessionsListAsync()
    {
        if (_brain.IsConnected)
        {
            try
            {
                await RefreshSessionsAsync(string.Empty).ConfigureAwait(true);
            }
            catch
            {
            }
        }
        return _sessions
            .Select(s => new MicroHudSessionEntry(
                s.Id,
                string.IsNullOrWhiteSpace(s.Title) ? UiStrings.T("Chat.NewSessionTitle") : s.Title,
                string.Equals(s.Id, _activeSessionId, StringComparison.Ordinal)))
            .ToArray();
    }

    public async Task SwitchSessionFromHudAsync(string sessionId)
    {
        if (!_brain.IsConnected || string.IsNullOrWhiteSpace(sessionId)) return;
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null) return;
        var resp = await _brain.LoadSessionAsync(sessionId).ConfigureAwait(true);
        _activeSessionId = sessionId;
        _messages.Clear();
        foreach (var entry in BrainEventParsers.ParseSessionTurns(resp.Result))
        {
            _messages.Add(ChatMessageItem.CreateFromFeedEntry(entry));
        }
        _suppressSessionSelection = true;
        try
        {
            SessionListBox.SelectedItem = _sessions.FirstOrDefault(s => s.Id == sessionId);
        }
        finally
        {
            _suppressSessionSelection = false;
        }
        EmitActiveChatPreview();
    }

    public async Task DeleteSessionFromHudAsync(string sessionId)
    {
        if (!_brain.IsConnected || string.IsNullOrWhiteSpace(sessionId)) return;
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null) return;
        var resp = await _brain.DeleteSessionAsync(sessionId).ConfigureAwait(true);
        string? nextSid = resp.Result.TryGetProperty("next_session_id", out var nextProp) && nextProp.ValueKind == JsonValueKind.String
            ? nextProp.GetString()
            : null;
        bool deletedActive = string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal) || string.IsNullOrEmpty(_activeSessionId);
        if (deletedActive)
        {
            _activeSessionId = null;
            _messages.Clear();
        }
        await RefreshSessionsAsync(string.Empty).ConfigureAwait(true);
        if (_sessions.Count == 0)
        {
            _activeSessionId = null;
            _messages.Clear();
            _latestTurnId = null;
            _latestTurnText = string.Empty;
            EmitActiveChatPreview();
        }
        else if (deletedActive)
        {
            var target = !string.IsNullOrEmpty(nextSid)
                ? _sessions.FirstOrDefault(s => s.Id == nextSid) ?? _sessions[0]
                : _sessions[0];
            await SwitchSessionFromHudAsync(target.Id).ConfigureAwait(true);
        }
    }
}

public readonly record struct MicroHudSessionEntry(string Id, string Title, bool IsActive);
