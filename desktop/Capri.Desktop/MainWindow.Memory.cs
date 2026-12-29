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
    private async Task LoadMemorySnapshotAsync()
    {
        if (_loadingMemory || !_brain.IsConnected) return;
        _loadingMemory = true;
        try
        {
            var resp = await _brain.GetMemorySnapshotAsync().ConfigureAwait(true);
            if (resp.Result.TryGetProperty("emotions", out var emo) && emo.ValueKind == JsonValueKind.Object)
            {
                var mood = emo.TryGetProperty("mood", out var mP) ? (mP.GetString() ?? "neutral") : "neutral";
                int trust = emo.TryGetProperty("trust", out var tP) && tP.TryGetInt32(out var tv) ? tv : 25;
                int irr = emo.TryGetProperty("irritation", out var iP) && iP.TryGetInt32(out var iv) ? iv : 0;
                int turns = emo.TryGetProperty("interaction_counter", out var cP) && cP.TryGetInt32(out var cv) ? cv : 0;
                var label = emo.TryGetProperty("relationship_label", out var lP) ? (lP.GetString() ?? "") : "";

                _lastMemoryTurns = turns;
                _lastRelationshipLabel = label;

                MemMoodText.Text = mood.ToUpperInvariant();
                MemTurnsText.Text = UiStrings.F("Memory.Interactions", turns);
                MemTrustValueText.Text = trust.ToString(CultureInfo.InvariantCulture);
                MemStageText.Text = string.IsNullOrWhiteSpace(label) ? UiStrings.T("Memory.DefaultStage") : label;
                double trustTrackW = MemTrustTrack?.ActualWidth > 20.0 ? MemTrustTrack.ActualWidth : 124.0;
                double trustFrac = Math.Clamp((trust + 100.0) / 200.0, 0.03, 1.0);
                MemTrustBar.Width = Math.Round(trustFrac * trustTrackW);

                MemIrritationValueText.Text = $"{irr} / 100";
                double irrTrackW = MemIrritationTrack?.ActualWidth > 20.0 ? MemIrritationTrack.ActualWidth : 124.0;
                double irrFrac = Math.Clamp(irr / 100.0, 0.03, 1.0);
                MemIrritationBar.Width = Math.Round(irrFrac * irrTrackW);
            }

            _memoryEntries.Clear();
            if (resp.Result.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in entries.EnumerateArray())
                {
                    var key = item.TryGetProperty("key", out var kP) ? (kP.GetString() ?? "") : "";
                    var fact = item.TryGetProperty("fact", out var fP) ? (fP.GetString() ?? "") : "";
                    var cat = item.TryGetProperty("category", out var cP) ? (cP.GetString() ?? "general") : "general";
                    if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(fact))
                    {
                        _memoryEntries.Add(new MemoryEntryItem(key, fact, cat));
                    }
                }
            }
            MemCountText.Text = FormatFactCount(_memoryEntries.Count);
            EmptyMemoryText.Visibility = _memoryEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _pendingMemories.Clear();
            if (resp.Result.TryGetProperty("pending", out var pend) && pend.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in pend.EnumerateArray())
                {
                    var id = item.TryGetProperty("id", out var idP) ? (idP.GetString() ?? "") : "";
                    var key = item.TryGetProperty("key", out var kP) ? (kP.GetString() ?? "") : "";
                    var fact = item.TryGetProperty("fact", out var fP) ? (fP.GetString() ?? "") : "";
                    var cat = item.TryGetProperty("category", out var cP) ? (cP.GetString() ?? "general") : "general";
                    if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(fact))
                    {
                        _pendingMemories.Add(new PendingMemoryItem(id, key, fact, cat));
                    }
                }
            }
            PendingMemoryCard.Visibility = _pendingMemories.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusLoadError", ex.Message);
        }
        finally
        {
            _loadingMemory = false;
        }
    }

    private void OnNewMemoryTextChanged(object sender, TextChangedEventArgs e)
    {
        NewMemoryPlaceholder.Visibility = string.IsNullOrEmpty(NewMemoryFactBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnMemoryRefreshClick(object sender, RoutedEventArgs e) => _ = LoadMemorySnapshotAsync();

    private async void OnAddMemoryClick(object sender, RoutedEventArgs e)
    {
        var fact = NewMemoryFactBox.Text.Trim();
        if (string.IsNullOrEmpty(fact)) return;
        var cat = ReadComboValue(NewMemoryCategoryCombo, "general");
        try
        {
            await _brain.UpsertMemoryAsync(fact, category: cat, importance: 3).ConfigureAwait(true);
            NewMemoryFactBox.Clear();
            MemoryStatusText.Text = UiStrings.T("Memory.StatusFactSaved");
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusFactSaveError", ex.Message);
        }
    }

    private async void OnDeleteMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string key }) return;
        try
        {
            await _brain.DeleteMemoryAsync(key).ConfigureAwait(true);
            MemoryStatusText.Text = UiStrings.T("Memory.StatusFactDeleted");
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusFactDeleteError", ex.Message);
        }
    }

    private async void OnApprovePendingMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string cid }) return;
        try
        {
            await _brain.DecidePendingMemoryAsync(cid, approve: true).ConfigureAwait(true);
            MemoryStatusText.Text = UiStrings.T("Memory.StatusApproved");
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusApproveError", ex.Message);
        }
    }

    private async void OnRejectPendingMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string cid }) return;
        try
        {
            await _brain.DecidePendingMemoryAsync(cid, approve: false).ConfigureAwait(true);
            MemoryStatusText.Text = UiStrings.T("Memory.StatusRejected");
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusRejectError", ex.Message);
        }
    }

    private async void OnResetCompanionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string scope }) return;
        var (title, prompt) = scope switch
        {
            "emotions" => (UiStrings.T("Memory.ResetEmotionsTitle"), UiStrings.T("Memory.ResetEmotionsPrompt")),
            "memory" => (UiStrings.T("Memory.ResetMemoryTitle"), UiStrings.T("Memory.ResetMemoryPrompt")),
            "sessions" => (UiStrings.T("Memory.ResetSessionsTitle"), UiStrings.T("Memory.ResetSessionsPrompt")),
            _ => (UiStrings.T("Memory.ResetFullTitle"), UiStrings.T("Memory.ResetFullPrompt")),
        };

        var confirm = System.Windows.MessageBox.Show(
            this,
            prompt,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            await _brain.ResetCompanionAsync(scope).ConfigureAwait(true);
            if (scope is "sessions" or "full")
            {
                ChatImageHelper.ClearMediaCache();
                _activeSessionId = null;
                _messages.Clear();
                _latestTurnId = null;
                _latestTurnText = string.Empty;
                EmitActiveChatPreview();
                await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            }
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
            MemoryStatusText.Text = scope switch
            {
                "emotions" => UiStrings.T("Memory.StatusResetEmotions"),
                "memory" => UiStrings.T("Memory.StatusResetMemory"),
                "sessions" => UiStrings.T("Memory.StatusResetSessions"),
                _ => UiStrings.T("Memory.StatusResetFull"),
            };
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusResetError", ex.Message);
        }
    }

    private async void OnExportBackupClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = UiStrings.T("Memory.BackupExportBtn"),
            Filter = "Capri Profile Backup (*.capri-backup.zip)|*.capri-backup.zip|ZIP Archive (*.zip)|*.zip",
            FileName = $"capri_profile_{DateTime.Now:yyyyMMdd_HHmmss}.capri-backup.zip",
            DefaultExt = ".zip",
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FileName))
        {
            return;
        }

        bool includeSecrets = BackupIncludeSecretsCheck.IsChecked == true;
        ExportBackupButton.IsEnabled = false;
        try
        {
            var resp = await _brain.ExportProfileBackupAsync(dlg.FileName, includeSecrets).ConfigureAwait(true);
            var savedPath = resp.Result.TryGetProperty("archive_path", out var p) && p.ValueKind == JsonValueKind.String
                ? (p.GetString() ?? dlg.FileName)
                : dlg.FileName;
            MemoryStatusText.Text = UiStrings.F("Memory.BackupExportOk", Path.GetFileName(savedPath));
            TermFooterStatusText.Text = MemoryStatusText.Text;
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.BackupExportErr", ex.Message);
        }
        finally
        {
            ExportBackupButton.IsEnabled = true;
        }
    }

    private async void OnImportBackupClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiStrings.T("Memory.BackupImportTitle"),
            Filter = "Capri Profile Backup (*.capri-backup.zip;*.zip)|*.capri-backup.zip;*.zip",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FileName))
        {
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            this,
            UiStrings.T("Memory.BackupImportPrompt"),
            UiStrings.T("Memory.BackupImportTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        bool restoreSecrets = BackupIncludeSecretsCheck.IsChecked == true;
        ImportBackupButton.IsEnabled = false;
        try
        {
            var resp = await _brain.ImportProfileBackupAsync(dlg.FileName, restoreSecrets).ConfigureAwait(true);
            int count = resp.Result.TryGetProperty("restored_files", out var rf) && rf.ValueKind == JsonValueKind.Array
                ? rf.GetArrayLength()
                : 0;
            _activeSessionId = null;
            _messages.Clear();
            _latestTurnId = null;
            _latestTurnText = string.Empty;
            EmitActiveChatPreview();
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
            await LoadOrganizerAsync().ConfigureAwait(true);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            await SafeLoadSettingsAsync().ConfigureAwait(true);
            MemoryStatusText.Text = UiStrings.F("Memory.BackupImportOk", count);
            TermFooterStatusText.Text = MemoryStatusText.Text;
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.BackupImportErr", ex.Message);
        }
        finally
        {
            ImportBackupButton.IsEnabled = true;
        }
    }

    // =========================================================================
}
