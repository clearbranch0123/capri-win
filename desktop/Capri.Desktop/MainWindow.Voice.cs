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
    private async void OnHeaderTtsToggleClick(object sender, RoutedEventArgs e) =>
        _ = await ToggleTtsFromHostAsync().ConfigureAwait(true);

    public async Task<(bool Ok, string ErrorMessage)> ToggleTtsFromHostAsync()
    {
        if (!_brain.IsConnected)
        {
            return (false, UiStrings.T("Hub.StatusBrainOffline"));
        }
        bool next = !_settingsSnap.TtsEnabled;
        try
        {
            await _brain.UpdateConfigAsync(new Dictionary<string, object?>
            {
                ["voice"] = new Dictionary<string, object?> { ["tts_enabled"] = next },
            }).ConfigureAwait(true);
            _settingsSnap.TtsEnabled = next;
            ApplySnapshotToUi(_settingsSnap);
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            var msg = UiStrings.F("Chat.TtsToggleError", ex.Message);
            AppendSystemNotice(msg);
            return (false, msg);
        }
    }

    private bool _piperRuReady;
    private bool _piperEnReady;
    private bool _piperDownloadInFlight;

    private bool IsActiveLangPiperReady() =>
        string.Equals(UiStrings.NormalizeLanguage(_settingsSnap.UiLanguage), "en", StringComparison.Ordinal)
            ? _piperEnReady
            : _piperRuReady;

    private void UpdateWakeAndVoskUi()
    {
        HeaderWakeToggleBtn.Content = _continuousVoiceActive ? UiStrings.T("Header.WakeOn") : UiStrings.T("Header.WakeOff");
        HeaderWakeToggleBtn.Foreground = _continuousVoiceActive
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
            : NavIdleFg;
        if (!_voskDownloadInFlight)
        {
            VoskModelStatusText.Text = _voskModelReady
                ? UiStrings.T("Settings.VoskReady")
                : UiStrings.T("Settings.VoskMissing");
            VoskModelStatusText.Foreground = _voskModelReady
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
            DownloadVoskButton.IsEnabled = !_voskModelReady;
            DownloadVoskButton.Visibility = _voskModelReady ? Visibility.Collapsed : Visibility.Visible;
        }
        if (!_piperDownloadInFlight)
        {
            bool piperReadyNow = IsActiveLangPiperReady();
            PiperModelStatusText.Text = piperReadyNow
                ? UiStrings.T("Settings.PiperReady")
                : UiStrings.T("Settings.PiperMissing");
            PiperModelStatusText.Foreground = piperReadyNow
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
            DownloadPiperButton.IsEnabled = !piperReadyNow;
            DownloadPiperButton.Visibility = piperReadyNow ? Visibility.Collapsed : Visibility.Visible;
        }
        if (!_continuousVoiceActive && !_voiceActive && !_voskDownloadInFlight && !_piperDownloadInFlight)
        {
            MicIndicatorPill.Visibility = Visibility.Collapsed;
        }
    }

    private void SetMicIndicator(string label, System.Windows.Media.Color dotColor, string? tooltip = null)
    {
        MicIndicatorText.Text = label;
        MicIndicatorDot.Fill = new SolidColorBrush(dotColor);
        MicIndicatorPill.ToolTip = tooltip;
        MicIndicatorPill.Visibility = Visibility.Visible;
    }

    public void HandleVoiceStateEvent(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return;
        string state = data.TryGetProperty("state", out var stP) && stP.ValueKind == JsonValueKind.String
            ? stP.GetString() ?? string.Empty
            : string.Empty;
        string source = data.TryGetProperty("source", out var srcP) && srcP.ValueKind == JsonValueKind.String
            ? srcP.GetString() ?? string.Empty
            : string.Empty;
        string processing = data.TryGetProperty("processing", out var prP) && prP.ValueKind == JsonValueKind.String
            ? prP.GetString() ?? string.Empty
            : string.Empty;

        switch (state)
        {
            case "standby":
                _continuousVoiceActive = true;
                UpdateWakeAndVoskUi();
                SetMicIndicator(
                    UiStrings.T("Header.MicLocalStandby"),
                    System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                    UiStrings.T("Header.MicTipLocal"));
                break;

            case "listening":
                SetMicIndicator(
                    UiStrings.T("Header.MicListening"),
                    System.Windows.Media.Color.FromRgb(0xFF, 0x2A, 0x6D),
                    UiStrings.T("Header.MicTipLocal"));
                break;

            case "transcribing":
                bool isLocal = string.Equals(processing, "local", StringComparison.OrdinalIgnoreCase);
                SetMicIndicator(
                    isLocal ? UiStrings.T("Header.MicSttLocal") : UiStrings.T("Header.MicSttCloud"),
                    isLocal
                        ? System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0)
                        : System.Windows.Media.Color.FromRgb(0xFB, 0xBF, 0x24),
                    isLocal ? UiStrings.T("Header.MicTipLocal") : UiStrings.T("Header.MicTipCloud"));
                break;

            case "downloading_model":
                int pct = data.TryGetProperty("percent", out var pctP)
                    && pctP.ValueKind == JsonValueKind.Number
                    && pctP.TryGetInt32(out var pv)
                    ? Math.Clamp(pv, 0, 100)
                    : 0;
                string dlModelId = data.TryGetProperty("model_id", out var midP) && midP.ValueKind == JsonValueKind.String
                    ? midP.GetString() ?? string.Empty
                    : string.Empty;
                if (dlModelId.StartsWith("piper-", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_piperDownloadInFlight) break;
                    PiperDownloadProgress.Visibility = Visibility.Visible;
                    PiperDownloadProgress.Value = pct;
                    PiperModelStatusText.Text = UiStrings.F("Settings.PiperDownloading", pct);
                    SetMicIndicator(
                        $"PIPER {pct}%",
                        System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                        UiStrings.F("Settings.PiperDownloading", pct));
                }
                else
                {
                    if (!_voskDownloadInFlight) break;
                    VoskDownloadProgress.Visibility = Visibility.Visible;
                    VoskDownloadProgress.Value = pct;
                    VoskModelStatusText.Text = UiStrings.F("Settings.VoskDownloading", pct);
                    SetMicIndicator(
                        $"VOSK {pct}%",
                        System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8),
                        UiStrings.F("Settings.VoskDownloading", pct));
                }
                break;

            case "wake_ready":
                if (data.TryGetProperty("text", out var wtP) && wtP.ValueKind == JsonValueKind.String)
                {
                    var wakeText = (wtP.GetString() ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(wakeText))
                    {
                        if (!_isStreamingTurn
                            && !_isHistoryMutationInFlight
                            && _activeRequestId is null)
                        {
                            _ = StreamChatTurnAsync(
                                wakeText,
                                source: "voice",
                                attachments: Array.Empty<ChatAttachment>(),
                                previewCallback: null);
                        }
                        else
                        {
                            InputBox.Text = string.IsNullOrWhiteSpace(InputBox.Text)
                                ? wakeText
                                : $"{InputBox.Text} {wakeText}";
                            InputBox.CaretIndex = InputBox.Text.Length;
                        }
                    }
                }
                break;

            case "idle":
                if (data.TryGetProperty("vosk_model_ready", out var vmP)
                    && (vmP.ValueKind == JsonValueKind.True || vmP.ValueKind == JsonValueKind.False))
                {
                    _voskModelReady = vmP.GetBoolean();
                }
                if (data.TryGetProperty("piper_ru_ready", out var pruP)
                    && (pruP.ValueKind == JsonValueKind.True || pruP.ValueKind == JsonValueKind.False))
                {
                    _piperRuReady = pruP.GetBoolean();
                }
                if (data.TryGetProperty("piper_en_ready", out var penP)
                    && (penP.ValueKind == JsonValueKind.True || penP.ValueKind == JsonValueKind.False))
                {
                    _piperEnReady = penP.GetBoolean();
                }
                if (string.Equals(source, "wake", StringComparison.Ordinal))
                {
                    _continuousVoiceActive = false;
                }
                UpdateWakeAndVoskUi();
                if (_continuousVoiceActive && !string.Equals(source, "wake", StringComparison.Ordinal))
                {
                    SetMicIndicator(
                        UiStrings.T("Header.MicLocalStandby"),
                        System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                        UiStrings.T("Header.MicTipLocal"));
                }
                else if (!_voiceActive && !_voskDownloadInFlight && !_piperDownloadInFlight)
                {
                    MicIndicatorPill.Visibility = Visibility.Collapsed;
                }
                break;

            case "error":
                if (_continuousVoiceActive)
                {
                    SetMicIndicator(
                        UiStrings.T("Header.MicLocalStandby"),
                        System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                        UiStrings.T("Header.MicTipLocal"));
                }
                else if (!_voiceActive && !_voskDownloadInFlight && !_piperDownloadInFlight)
                {
                    MicIndicatorPill.Visibility = Visibility.Collapsed;
                }
                UpdateWakeAndVoskUi();
                break;
        }
    }

    private async void OnHeaderWakeToggleClick(object sender, RoutedEventArgs e) =>
        _ = await ToggleWakeFromHostAsync().ConfigureAwait(true);

    public async Task<(bool Ok, string ErrorMessage)> ToggleWakeFromHostAsync()
    {
        if (!_brain.IsConnected)
        {
            return (false, UiStrings.T("Hub.StatusBrainOffline"));
        }
        HeaderWakeToggleBtn.IsEnabled = false;
        try
        {
            if (_continuousVoiceActive)
            {
                await _brain.StopVoiceAsync().ConfigureAwait(true);
                _continuousVoiceActive = false;
                UpdateWakeAndVoskUi();
                MicIndicatorPill.Visibility = Visibility.Collapsed;
                return (true, string.Empty);
            }
            else
            {
                if (!_settingsSnap.WakeWordEnabled)
                {
                    await _brain.ToggleWakeWordAsync(true).ConfigureAwait(true);
                    _settingsSnap.WakeWordEnabled = true;
                    WakeWordCheck.IsChecked = true;
                }
                var resp = await _brain.StartVoiceAsync(mode: "continuous").ConfigureAwait(true);
                bool active = resp.Result.TryGetProperty("active", out var actP) && actP.ValueKind == JsonValueKind.True;
                _continuousVoiceActive = active;
                UpdateWakeAndVoskUi();
                if (active)
                {
                    SetMicIndicator(
                        UiStrings.T("Header.MicLocalStandby"),
                        System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                        UiStrings.T("Header.MicTipLocal"));
                }
                return (true, string.Empty);
            }
        }
        catch (BrainRpcException rpcEx) when (string.Equals(rpcEx.Code, "vosk_model_missing", StringComparison.Ordinal))
        {
            var msg = UiStrings.T("Chat.WakeNeedModel");
            AppendSystemNotice(msg);
            return (false, msg);
        }
        catch (Exception ex)
        {
            var msg = UiStrings.F("Chat.VoiceError", ex.Message);
            AppendSystemNotice(msg);
            return (false, msg);
        }
        finally
        {
            HeaderWakeToggleBtn.IsEnabled = true;
        }
    }

    private async void OnDownloadVoskClick(object sender, RoutedEventArgs e)
    {
        if (!_brain.IsConnected || _voskDownloadInFlight || _piperDownloadInFlight) return;
        _voskDownloadInFlight = true;
        DownloadVoskButton.IsEnabled = false;
        VoskDownloadProgress.Visibility = Visibility.Visible;
        VoskDownloadProgress.Value = 0;
        VoskModelStatusText.Text = UiStrings.F("Settings.VoskDownloading", 0);
        try
        {
            var resp = await _brain.DownloadVoiceModelAsync(
                onEvent: ev =>
                {
                    if (ev.EventType == "voice.state")
                    {
                        var payload = ev.Data.Clone();
                        Dispatcher.InvokeAsync(() => HandleVoiceStateEvent(payload));
                    }
                }).ConfigureAwait(true);
            bool ready = resp.Result.TryGetProperty("ready", out var rP) && rP.ValueKind == JsonValueKind.True;
            _voskModelReady = ready;
            if (ready)
            {
                AppendSystemNotice(UiStrings.T("Settings.VoskDownloadOk"));
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Settings.VoskDownloadErr", ex.Message));
        }
        finally
        {
            _voskDownloadInFlight = false;
            VoskDownloadProgress.Visibility = Visibility.Collapsed;
            UpdateWakeAndVoskUi();
            if (!_continuousVoiceActive && !_voiceActive)
            {
                MicIndicatorPill.Visibility = Visibility.Collapsed;
            }
        }
    }

    private async void OnDownloadPiperClick(object sender, RoutedEventArgs e)
    {
        if (!_brain.IsConnected || _piperDownloadInFlight || _voskDownloadInFlight) return;
        _piperDownloadInFlight = true;
        DownloadPiperButton.IsEnabled = false;
        PiperDownloadProgress.Visibility = Visibility.Visible;
        PiperDownloadProgress.Value = 0;
        PiperModelStatusText.Text = UiStrings.F("Settings.PiperDownloading", 0);
        try
        {
            string targetId = string.Equals(UiStrings.NormalizeLanguage(_settingsSnap.UiLanguage), "en", StringComparison.Ordinal)
                ? "piper-en"
                : "piper-ru";
            var resp = await _brain.DownloadVoiceModelAsync(
                modelId: targetId,
                onEvent: ev =>
                {
                    if (ev.EventType == "voice.state")
                    {
                        var payload = ev.Data.Clone();
                        Dispatcher.InvokeAsync(() => HandleVoiceStateEvent(payload));
                    }
                }).ConfigureAwait(true);
            bool ready = resp.Result.TryGetProperty("ready", out var rP) && rP.ValueKind == JsonValueKind.True;
            if (targetId == "piper-en") _piperEnReady = ready;
            else _piperRuReady = ready;
            if (ready)
            {
                SettingsStatusText.Text = UiStrings.T("Settings.PiperDownloadOk");
            }
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.PiperDownloadErr", ex.Message);
        }
        finally
        {
            _piperDownloadInFlight = false;
            PiperDownloadProgress.Visibility = Visibility.Collapsed;
            UpdateWakeAndVoskUi();
            if (_continuousVoiceActive)
            {
                SetMicIndicator(
                    UiStrings.T("Header.MicLocalStandby"),
                    System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                    UiStrings.T("Header.MicTipLocal"));
            }
            else if (!_voiceActive && !_voskDownloadInFlight)
            {
                MicIndicatorPill.Visibility = Visibility.Collapsed;
            }
        }
    }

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
        MicButton.Content = UiStrings.T("Chat.VoiceListening");
        try
        {
            var resp = await _brain.StartVoiceAsync(
                mode: "ptt",
                onEvent: ev =>
                {
                    if (ev.EventType == "voice.state")
                    {
                        var payload = ev.Data.Clone();
                        Dispatcher.InvokeAsync(() =>
                        {
                            HandleVoiceStateEvent(payload);
                            if (payload.TryGetProperty("state", out var stP))
                            {
                                var st = stP.GetString() ?? "listening";
                                MicButton.Content = st switch
                                {
                                    "transcribing" => "STT...",
                                    "listening" => UiStrings.T("Chat.VoiceStop"),
                                    _ => UiStrings.T("Chat.VoiceBtn"),
                                };
                            }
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
            AppendSystemNotice(UiStrings.F("Chat.VoiceError", ex.Message));
        }
        finally
        {
            _voiceActive = false;
            MicButton.Content = UiStrings.T("Chat.VoiceBtn");
            UpdateWakeAndVoskUi();
        }
    }

    public async Task<string?> CaptureVoiceWithStatusAsync(Action<string>? onStateChanged)
    {
        var resp = await _brain.StartVoiceAsync(
            mode: "ptt",
            onEvent: ev =>
            {
                if (ev.EventType == "voice.state" &&
                    ev.Data.TryGetProperty("state", out var stP))
                {
                    var st = stP.GetString() ?? "listening";
                    onStateChanged?.Invoke(st);
                }
            }).ConfigureAwait(true);
        return resp.Result.TryGetProperty("text", out var tP) ? tP.GetString()?.Trim() : null;
    }

    public async Task StopVoiceCaptureAsync()
    {
        try
        {
            await _brain.StopVoiceAsync().ConfigureAwait(false);
        }
        catch
        {
        }
    }
}
