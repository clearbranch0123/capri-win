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
    private async Task SafeLoadSettingsAsync()
    {
        try
        {
            await LoadSettingsFromBrainAsync(syncAvatar: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusLoadError", ex.Message);
        }
    }

    private async Task LoadSettingsFromBrainAsync(bool syncAvatar = false)
    {
        if (_loadingSettings || _savingSettings) return;
        _loadingSettings = true;
        try
        {
            var cfgResp = await _brain.GetConfigAsync().ConfigureAwait(true);
            if (!cfgResp.Result.TryGetProperty("config", out var cfgObj)) return;

            _settingsSnap = ConfigPatchBuilder.FromBrainConfig(cfgObj);
            if (cfgResp.Result.TryGetProperty("vosk_model_ready", out var vmrP)
                && (vmrP.ValueKind == JsonValueKind.True || vmrP.ValueKind == JsonValueKind.False))
            {
                _voskModelReady = vmrP.GetBoolean();
            }
            if (cfgResp.Result.TryGetProperty("continuous_voice_active", out var cvaP)
                && (cvaP.ValueKind == JsonValueKind.True || cvaP.ValueKind == JsonValueKind.False))
            {
                _continuousVoiceActive = cvaP.GetBoolean();
            }

            bool firstRunFallbackKeepEn = false;
            if (_autoDetectFirstRunEnglish && !_firstRunLangChecked)
            {
                if (string.Equals(UiStrings.NormalizeLanguage(_settingsSnap.UiLanguage), "ru", StringComparison.Ordinal))
                {
                    try
                    {
                        await _brain.UpdateConfigAsync(new Dictionary<string, object?>
                        {
                            ["ui"] = new Dictionary<string, object?> { ["language"] = "en" },
                            ["voice"] = new Dictionary<string, object?> { ["stt_language"] = "en" },
                        }).ConfigureAwait(true);
                        _settingsSnap.UiLanguage = "en";
                        _settingsSnap.SttLanguage = "en";
                        _firstRunLangChecked = true;
                    }
                    catch
                    {
                        // Do not flip first-run EN user back to RU or persist "ru" in sidecar on transient RPC error.
                        _settingsSnap.UiLanguage = "en";
                        firstRunFallbackKeepEn = true;
                    }
                }
                else
                {
                    _firstRunLangChecked = true;
                }
            }

            if (!firstRunFallbackKeepEn)
            {
                UiLanguageApplied?.Invoke(_settingsSnap.UiLanguage);
            }
            ApplySnapshotToUi(_settingsSnap);

            if (syncAvatar)
            {
                try
                {
                    await _avatar.SendConfigSyncAsync(
                        avatarLayer: _settingsSnap.AvatarLayer,
                        uiLanguage: _settingsSnap.UiLanguage,
                        companionMode: _settingsSnap.CompanionMode,
                        physicsEnabled: _settingsSnap.PhysicsEnabled,
                        gameModeEnabled: _settingsSnap.GameModeEnabled,
                        reducedMotion: _settingsSnap.ReducedMotion,
                        autoAvatarPoses: _settingsSnap.AutoAvatarPoses,
                        autonomousLifeEnabled: _settingsSnap.AutonomousLife).ConfigureAwait(true);
                }
                catch
                {
                }
            }
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private void ApplySnapshotToUi(SharedSettingsSnapshot snap)
    {
        var policyUpper = snap.ToolPolicy.ToUpperInvariant();
        PolicyBadgeText.Text = policyUpper;
        PolicyBadgePill.ToolTip = UiStrings.F("Header.PolicyTipValue", policyUpper);
        ModelBadgeText.Text = string.IsNullOrWhiteSpace(snap.LlmModel) ? snap.LlmProvider : snap.LlmModel;
        var voiceSummary = $"{(snap.TtsEnabled ? snap.TtsEngine : UiStrings.T("Chat.TtsDisabledShort"))} · STT {snap.SttMode}";
        HubVoiceSummary.Text = voiceSummary;
        SidebarVoiceText.Text = voiceSummary;
        SidebarModeText.Text = snap.CompanionMode.ToUpperInvariant();
        HeaderTtsToggleBtn.Content = snap.TtsEnabled ? UiStrings.T("Header.TtsOn") : UiStrings.T("Header.TtsOff");
        HeaderTtsToggleBtn.Foreground = snap.TtsEnabled
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
            : NavIdleFg;
        UpdateWakeAndVoskUi();
        SelectLayerCombo(snap.AvatarLayer);
        HighlightHubMode(snap.CompanionMode);

        // Settings form fields
        SelectComboValue(LlmProviderCombo, snap.LlmProvider);
        LlmBaseUrlBox.Text = snap.LlmBaseUrl;
        LlmModelBox.Text = snap.LlmModel;
        LlmTempBox.Text = snap.LlmTemperature.ToString(CultureInfo.InvariantCulture);
        LlmMaxTokensBox.Text = snap.LlmMaxTokens.ToString(CultureInfo.InvariantCulture);

        TtsEnabledCheck.IsChecked = snap.TtsEnabled;
        SelectComboValue(TtsEngineCombo, snap.TtsEngine);
        SelectComboValue(SttModeCombo, snap.SttMode);
        SelectComboValue(SttLangCombo, snap.SttLanguage);
        WakeWordCheck.IsChecked = snap.WakeWordEnabled;
        BargeInCheck.IsChecked = snap.BargeInEnabled;

        VisionEnabledCheck.IsChecked = snap.VisionEnabled;
        SelectComboValue(VisionProviderCombo, snap.VisionProvider);
        VisionModelBox.Text = snap.VisionModel;
        CompanionNameBox.Text = snap.CompanionName;
        UserNameBox.Text = snap.UserName;
        SelectComboValue(CompanionModeCombo, snap.CompanionMode);
        ProactiveCheck.IsChecked = snap.ProactiveEnabled;

        SelectComboValue(UiLangCombo, snap.UiLanguage);
        SelectComboValue(PolicyCombo, snap.ToolPolicy);
        SelectComboValue(AvatarLayerCombo, snap.AvatarLayer);
        AllowReadShellCheck.IsChecked = snap.AllowShellReadOnly;
        PhysicsCheck.IsChecked = snap.PhysicsEnabled;
        GameModeCheck.IsChecked = snap.GameModeEnabled;
        ReducedMotionCheck.IsChecked = snap.ReducedMotion;
        AutoPosesCheck.IsChecked = snap.AutoAvatarPoses;
        AutonomousCheck.IsChecked = snap.AutonomousLife;

        SelectComboValue(BackdropCombo, _sidecar.ThemeBackdrop);
        HeartbeatBox.Text = _sidecar.HeartbeatMs.ToString(CultureInfo.InvariantCulture);
        OpenDeckOnStartupCheck.IsChecked = _sidecar.OpenCyberdeckOnStartup;
        GlobalHotkeysCheck.IsChecked = _sidecar.GlobalHotkeysEnabled;
        AutoAvatarCheck.IsChecked = _sidecar.AutoStartAvatar;
    }

    private static void SelectComboValue(System.Windows.Controls.ComboBox combo, string value)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem cbi &&
                string.Equals(cbi.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = cbi;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static string ReadComboValue(System.Windows.Controls.ComboBox combo, string fallback) =>
        combo.SelectedItem is ComboBoxItem cbi ? (cbi.Content?.ToString() ?? fallback) : fallback;

    private void SelectLayerCombo(string layer) => SelectComboValue(LayerCombo, layer);

    private async void OnReloadSettingsClick(object sender, RoutedEventArgs e)
    {
        SettingsStatusText.Text = UiStrings.T("Settings.StatusLoading");
        try
        {
            await LoadSettingsFromBrainAsync(syncAvatar: false).ConfigureAwait(true);
            SettingsStatusText.Text = UiStrings.T("Settings.StatusReloaded");
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusLoadError", ex.Message);
        }
    }

    private async void OnSaveSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_savingSettings) return;
        _savingSettings = true;
        SaveSettingsButton.IsEnabled = false;
        SettingsStatusText.Text = UiStrings.T("Settings.StatusSaving");

        try
        {
            _settingsSnap.LlmProvider = ReadComboValue(LlmProviderCombo, _settingsSnap.LlmProvider);
            _settingsSnap.LlmBaseUrl = LlmBaseUrlBox.Text.Trim();
            _settingsSnap.LlmModel = LlmModelBox.Text.Trim();
            if (double.TryParse(LlmTempBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double temp))
                _settingsSnap.LlmTemperature = Math.Clamp(temp, 0.0, 2.0);
            if (int.TryParse(LlmMaxTokensBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxTok))
                _settingsSnap.LlmMaxTokens = Math.Clamp(maxTok, 64, 131_072);

            _settingsSnap.TtsEnabled = TtsEnabledCheck.IsChecked == true;
            _settingsSnap.TtsEngine = ReadComboValue(TtsEngineCombo, _settingsSnap.TtsEngine);
            _settingsSnap.SttMode = ReadComboValue(SttModeCombo, _settingsSnap.SttMode);
            _settingsSnap.SttLanguage = ReadComboValue(SttLangCombo, _settingsSnap.SttLanguage);
            _settingsSnap.WakeWordEnabled = WakeWordCheck.IsChecked == true;
            _settingsSnap.BargeInEnabled = BargeInCheck.IsChecked == true;

            _settingsSnap.VisionEnabled = VisionEnabledCheck.IsChecked == true;
            _settingsSnap.VisionProvider = ReadComboValue(VisionProviderCombo, _settingsSnap.VisionProvider);
            _settingsSnap.VisionModel = VisionModelBox.Text.Trim();
            _settingsSnap.CompanionName = CompanionNameBox.Text.Trim();
            _settingsSnap.UserName = UserNameBox.Text.Trim();
            _settingsSnap.CompanionMode = ReadComboValue(CompanionModeCombo, _settingsSnap.CompanionMode);
            _settingsSnap.ProactiveEnabled = ProactiveCheck.IsChecked == true;

            _settingsSnap.UiLanguage = ReadComboValue(UiLangCombo, _settingsSnap.UiLanguage);
            _settingsSnap.ToolPolicy = ReadComboValue(PolicyCombo, _settingsSnap.ToolPolicy);
            _settingsSnap.AvatarLayer = ReadComboValue(AvatarLayerCombo, _settingsSnap.AvatarLayer);
            _settingsSnap.AllowShellReadOnly = AllowReadShellCheck.IsChecked == true;
            _settingsSnap.PhysicsEnabled = PhysicsCheck.IsChecked == true;
            _settingsSnap.GameModeEnabled = GameModeCheck.IsChecked == true;
            _settingsSnap.ReducedMotion = ReducedMotionCheck.IsChecked == true;
            _settingsSnap.AutoAvatarPoses = AutoPosesCheck.IsChecked == true;
            _settingsSnap.AutonomousLife = AutonomousCheck.IsChecked == true;

            await _brain.UpdateConfigAsync(ConfigPatchBuilder.BuildPatch(_settingsSnap)).ConfigureAwait(true);
            if (!_settingsSnap.WakeWordEnabled && _continuousVoiceActive)
            {
                try
                {
                    await _brain.StopVoiceAsync().ConfigureAwait(true);
                }
                catch
                {
                }
                _continuousVoiceActive = false;
                UpdateWakeAndVoskUi();
            }

            var llmKey = LlmApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(llmKey))
            {
                await _brain.SetSecretAsync(ConfigPatchBuilder.ProviderSecretKey(_settingsSnap.LlmProvider), llmKey).ConfigureAwait(true);
                LlmApiKeyBox.Clear();
            }

            var groqKey = GroqApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(groqKey))
            {
                await _brain.SetSecretAsync("GROQ_API_KEY", groqKey).ConfigureAwait(true);
                GroqApiKeyBox.Clear();
            }

            var fishKey = FishApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(fishKey))
            {
                await _brain.SetSecretAsync("FISH_AUDIO_API_KEY", fishKey).ConfigureAwait(true);
                FishApiKeyBox.Clear();
            }

            var elevenKey = ElevenApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(elevenKey))
            {
                await _brain.SetSecretAsync("ELEVENLABS_API_KEY", elevenKey).ConfigureAwait(true);
                ElevenApiKeyBox.Clear();
            }

            var geminiKey = GeminiApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(geminiKey))
            {
                await _brain.SetSecretAsync("GEMINI_API_KEY", geminiKey).ConfigureAwait(true);
                GeminiApiKeyBox.Clear();
            }

            _sidecar.ThemeBackdrop = ReadComboValue(BackdropCombo, _sidecar.ThemeBackdrop);
            if (int.TryParse(HeartbeatBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hb))
                _sidecar.HeartbeatMs = Math.Clamp(hb, 1000, 60_000);
            _sidecar.OpenCyberdeckOnStartup = OpenDeckOnStartupCheck.IsChecked == true;
            _sidecar.GlobalHotkeysEnabled = GlobalHotkeysCheck.IsChecked == true;
            _sidecar.StartMinimized = !_sidecar.OpenCyberdeckOnStartup;
            _sidecar.AutoStartAvatar = AutoAvatarCheck.IsChecked == true;
            _sidecar.UiLanguage = UiStrings.NormalizeLanguage(_settingsSnap.UiLanguage);
            DesktopSidecarStore.Save(_sidecar);

            await _avatar.SendConfigSyncAsync(
                avatarLayer: _settingsSnap.AvatarLayer,
                uiLanguage: _settingsSnap.UiLanguage,
                companionMode: _settingsSnap.CompanionMode,
                physicsEnabled: _settingsSnap.PhysicsEnabled,
                gameModeEnabled: _settingsSnap.GameModeEnabled,
                reducedMotion: _settingsSnap.ReducedMotion,
                autoAvatarPoses: _settingsSnap.AutoAvatarPoses,
                autonomousLifeEnabled: _settingsSnap.AutonomousLife).ConfigureAwait(true);

            UiLanguageApplied?.Invoke(_settingsSnap.UiLanguage);
            ApplySnapshotToUi(_settingsSnap);
            SettingsSaved?.Invoke();
            SettingsStatusText.Text = UiStrings.T("Settings.StatusSaved");
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusSaveError", ex.Message);
        }
        finally
        {
            _savingSettings = false;
            SaveSettingsButton.IsEnabled = true;
        }
    }

    // =========================================================================
    // INPUT, ATTACHMENTS, VOICE & CHAT STREAMING
}
