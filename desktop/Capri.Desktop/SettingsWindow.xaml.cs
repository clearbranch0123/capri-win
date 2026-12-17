using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Capri.Desktop.Core.Config;
using Capri.Desktop.Core.Ipc;

namespace Capri.Desktop;

public partial class SettingsWindow : Window
{
    private readonly BrainIpcClient _brain;
    private readonly AvatarIpcClient _avatar;
    private readonly DesktopSidecarConfig _sidecar;
    private SharedSettingsSnapshot _snap = new();

    public SettingsWindow(
        BrainIpcClient brain,
        AvatarIpcClient avatar,
        DesktopSidecarConfig sidecar,
        SharedSettingsSnapshot initialSnapshot)
    {
        _brain = brain;
        _avatar = avatar;
        _sidecar = sidecar;
        _snap = initialSnapshot;

        InitializeComponent();
        PopulateFields();
    }

    private void PopulateFields()
    {
        SelectComboValue(LlmProviderCombo, _snap.LlmProvider);
        LlmBaseUrlBox.Text = _snap.LlmBaseUrl;
        LlmModelBox.Text = _snap.LlmModel;
        LlmTempBox.Text = _snap.LlmTemperature.ToString(CultureInfo.InvariantCulture);
        LlmMaxTokensBox.Text = _snap.LlmMaxTokens.ToString(CultureInfo.InvariantCulture);

        TtsEnabledCheck.IsChecked = _snap.TtsEnabled;
        SelectComboValue(TtsEngineCombo, _snap.TtsEngine);
        SelectComboValue(SttModeCombo, _snap.SttMode);
        SelectComboValue(SttLangCombo, _snap.SttLanguage);
        WakeWordCheck.IsChecked = _snap.WakeWordEnabled;
        BargeInCheck.IsChecked = _snap.BargeInEnabled;

        VisionEnabledCheck.IsChecked = _snap.VisionEnabled;
        SelectComboValue(VisionProviderCombo, _snap.VisionProvider);
        VisionModelBox.Text = _snap.VisionModel;
        CompanionNameBox.Text = _snap.CompanionName;
        UserNameBox.Text = _snap.UserName;
        SelectComboValue(CompanionModeCombo, _snap.CompanionMode);
        ProactiveCheck.IsChecked = _snap.ProactiveEnabled;

        SelectComboValue(UiLangCombo, _snap.UiLanguage);
        SelectComboValue(PolicyCombo, _snap.ToolPolicy);
        SelectComboValue(AvatarLayerCombo, _snap.AvatarLayer);
        AllowReadShellCheck.IsChecked = _snap.AllowShellReadOnly;
        PhysicsCheck.IsChecked = _snap.PhysicsEnabled;
        GameModeCheck.IsChecked = _snap.GameModeEnabled;
        ReducedMotionCheck.IsChecked = _snap.ReducedMotion;
        AutoPosesCheck.IsChecked = _snap.AutoAvatarPoses;
        AutonomousCheck.IsChecked = _snap.AutonomousLife;

        SelectComboValue(BackdropCombo, _sidecar.ThemeBackdrop);
        HeartbeatBox.Text = _sidecar.HeartbeatMs.ToString(CultureInfo.InvariantCulture);
        StartMinCheck.IsChecked = _sidecar.StartMinimized;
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

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = false;
        StatusText.Text = "Saving...";

        try
        {
            _snap.LlmProvider = ReadComboValue(LlmProviderCombo, _snap.LlmProvider);
            _snap.LlmBaseUrl = LlmBaseUrlBox.Text.Trim();
            _snap.LlmModel = LlmModelBox.Text.Trim();
            if (double.TryParse(LlmTempBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double temp))
                _snap.LlmTemperature = Math.Clamp(temp, 0.0, 2.0);
            if (int.TryParse(LlmMaxTokensBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxTok))
                _snap.LlmMaxTokens = Math.Clamp(maxTok, 64, 131_072);

            _snap.TtsEnabled = TtsEnabledCheck.IsChecked == true;
            _snap.TtsEngine = ReadComboValue(TtsEngineCombo, _snap.TtsEngine);
            _snap.SttMode = ReadComboValue(SttModeCombo, _snap.SttMode);
            _snap.SttLanguage = ReadComboValue(SttLangCombo, _snap.SttLanguage);
            _snap.WakeWordEnabled = WakeWordCheck.IsChecked == true;
            _snap.BargeInEnabled = BargeInCheck.IsChecked == true;

            _snap.VisionEnabled = VisionEnabledCheck.IsChecked == true;
            _snap.VisionProvider = ReadComboValue(VisionProviderCombo, _snap.VisionProvider);
            _snap.VisionModel = VisionModelBox.Text.Trim();
            _snap.CompanionName = CompanionNameBox.Text.Trim();
            _snap.UserName = UserNameBox.Text.Trim();
            _snap.CompanionMode = ReadComboValue(CompanionModeCombo, _snap.CompanionMode);
            _snap.ProactiveEnabled = ProactiveCheck.IsChecked == true;

            _snap.UiLanguage = ReadComboValue(UiLangCombo, _snap.UiLanguage);
            _snap.ToolPolicy = ReadComboValue(PolicyCombo, _snap.ToolPolicy);
            _snap.AvatarLayer = ReadComboValue(AvatarLayerCombo, _snap.AvatarLayer);
            _snap.AllowShellReadOnly = AllowReadShellCheck.IsChecked == true;
            _snap.PhysicsEnabled = PhysicsCheck.IsChecked == true;
            _snap.GameModeEnabled = GameModeCheck.IsChecked == true;
            _snap.ReducedMotion = ReducedMotionCheck.IsChecked == true;
            _snap.AutoAvatarPoses = AutoPosesCheck.IsChecked == true;
            _snap.AutonomousLife = AutonomousCheck.IsChecked == true;

            await _brain.UpdateConfigAsync(ConfigPatchBuilder.BuildPatch(_snap)).ConfigureAwait(true);

            var llmKey = LlmApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(llmKey))
                await _brain.SetSecretAsync(ConfigPatchBuilder.ProviderSecretKey(_snap.LlmProvider), llmKey).ConfigureAwait(true);

            var fishKey = FishApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(fishKey))
                await _brain.SetSecretAsync("FISH_AUDIO_API_KEY", fishKey).ConfigureAwait(true);

            var elevenKey = ElevenApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(elevenKey))
                await _brain.SetSecretAsync("ELEVENLABS_API_KEY", elevenKey).ConfigureAwait(true);

            var geminiKey = GeminiApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(geminiKey))
                await _brain.SetSecretAsync("GEMINI_API_KEY", geminiKey).ConfigureAwait(true);

            _sidecar.ThemeBackdrop = ReadComboValue(BackdropCombo, _sidecar.ThemeBackdrop);
            if (int.TryParse(HeartbeatBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hb))
                _sidecar.HeartbeatMs = Math.Clamp(hb, 1000, 60_000);
            _sidecar.StartMinimized = StartMinCheck.IsChecked == true;
            _sidecar.AutoStartAvatar = AutoAvatarCheck.IsChecked == true;
            DesktopSidecarStore.Save(_sidecar);

            await _avatar.SendConfigSyncAsync(
                avatarLayer: _snap.AvatarLayer,
                uiLanguage: _snap.UiLanguage,
                companionMode: _snap.CompanionMode,
                physicsEnabled: _snap.PhysicsEnabled,
                gameModeEnabled: _snap.GameModeEnabled,
                reducedMotion: _snap.ReducedMotion).ConfigureAwait(true);

            DialogResult = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
