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
    private bool _applyingSettingsUi;

    private static readonly IReadOnlyDictionary<string, (string BaseUrl, string[] Models)> SettingsProviderPresets =
        new Dictionary<string, (string, string[])>(StringComparer.OrdinalIgnoreCase)
        {
            ["groq"] = ("https://api.groq.com/openai/v1", new[] { "openai/gpt-oss-120b", "qwen/qwen3.8-27b", "openai/gpt-oss-20b", "llama-3.3-70b-versatile" }),
            ["deepseek"] = ("https://api.deepseek.com", new[] { "deepseek-flash", "deepseek-v4-pro", "deepseek-chat", "deepseek-reasoner" }),
            ["gemini"] = ("https://generativelanguage.googleapis.com/v1beta/openai/", new[] { "gemini-2.5-flash", "gemini-2.5-pro", "gemini-2.5-flash-lite" }),
            ["openrouter"] = ("https://openrouter.ai/api/v1", new[] { "deepseek/deepseek-chat", "openai/gpt-4o-mini", "anthropic/claude-3.5-sonnet" }),
            ["openai"] = ("https://api.openai.com/v1", new[] { "gpt-4o-mini", "gpt-4o" }),
            ["sambanova"] = ("https://api.sambanova.ai/v1", new[] { "Meta-Llama-3.3-70B-Instruct", "gpt-oss-120b", "MiniMax-M3.1-Flash", "gemma-4-31B-it" }),
            ["ollama"] = ("http://localhost:11434/v1", new[] { "llama3.2", "qwen2.5:7b", "deepseek-r1:8b", "mistral" }),
            ["lmstudio"] = ("http://localhost:1234/v1", new[] { "local-model" }),
            ["local"] = ("http://localhost:11434/v1", new[] { "llama3.2", "local-model" }),
        };

    private void PopulateLlmModelChoices(string provider, string? preferredModel)
    {
        LlmModelBox.Items.Clear();
        if (SettingsProviderPresets.TryGetValue(provider ?? string.Empty, out var preset))
        {
            foreach (var m in preset.Models)
            {
                LlmModelBox.Items.Add(m);
            }
            var target = !string.IsNullOrWhiteSpace(preferredModel)
                ? preferredModel.Trim()
                : (preset.Models.Length > 0 ? preset.Models[0] : string.Empty);
            if (!string.IsNullOrWhiteSpace(target) && !LlmModelBox.Items.Contains(target))
            {
                LlmModelBox.Items.Insert(0, target);
            }
            LlmModelBox.Text = target;
        }
        else if (!string.IsNullOrWhiteSpace(preferredModel))
        {
            LlmModelBox.Text = preferredModel.Trim();
        }
    }

    private static bool IsInsideComboBoxToggle(DependencyObject? source)
    {
        if (source is not System.Windows.Controls.Primitives.ToggleButton) return false;
        var cur = source;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.ComboBox) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void OnSettingsFieldDirty(object sender, RoutedEventArgs e)
    {
        if (_applyingSettingsUi || _loadingSettings || _savingSettings || !IsLoaded || SettingsStatusText is null) return;
        if (e.OriginalSource is DependencyObject src && IsInsideComboBoxToggle(src)) return;
        SettingsStatusText.Text = UiStrings.T("Settings.StatusUnsaved");
    }

    private void OnSettingsComboSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSettingsUi || _loadingSettings || _savingSettings || !IsLoaded || SettingsStatusText is null) return;
        if (e.OriginalSource is System.Windows.Controls.ComboBox)
        {
            SettingsStatusText.Text = UiStrings.T("Settings.StatusUnsaved");
        }
    }

    private void OnOpenCareCheckInsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var profileDir = Capri.Desktop.Core.Native.Win32PipeNames.ResolveProfileDir();
            Directory.CreateDirectory(profileDir);
            var path = Path.Combine(profileDir, "check_ins.md");
            if (!File.Exists(path))
            {
                var lang = UiStrings.NormalizeLanguage(_settingsSnap.UiLanguage);
                var template = UiStrings.T("Settings.CareCheckInsTemplate", lang);
                File.WriteAllText(path, template, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusSaveError", ex.Message);
        }
    }

    private void PopulateAvatarSkinsCombo(string selectedSkin)
    {
        var skins = AvatarSkinManager.ListSkins();
        var norm = AvatarSkinManager.SanitizeSkinId(selectedSkin);
        AvatarSkinCombo.Items.Clear();
        foreach (var s in skins)
        {
            AvatarSkinCombo.Items.Add(new ComboBoxItem { Content = s });
        }
        if (!skins.Contains(norm, StringComparer.OrdinalIgnoreCase))
        {
            AvatarSkinCombo.Items.Add(new ComboBoxItem { Content = norm });
        }
        SelectComboValue(AvatarSkinCombo, norm);
    }

    private void OnImportSkinClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiStrings.T("Settings.SkinImportTitle"),
            Filter = "Capri Skin ZIP (*.zip)|*.zip",
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FileName)) return;
        try
        {
            var imported = AvatarSkinManager.ImportSkinZip(dlg.FileName);
            _applyingSettingsUi = true;
            try
            {
                PopulateAvatarSkinsCombo(imported);
            }
            finally
            {
                _applyingSettingsUi = false;
            }
            SettingsStatusText.Text = UiStrings.F("Settings.SkinImported", imported);
            if (string.Equals(imported, _settingsSnap.AvatarSkin, StringComparison.OrdinalIgnoreCase))
            {
                _ = _avatar.SendControlAsync("reload_sprites");
            }
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusSaveError", ex.Message);
        }
    }

    private void OnExportSkinTemplateClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = UiStrings.T("Settings.SkinTemplateTitle"),
            Filter = "ZIP Archive (*.zip)|*.zip",
            DefaultExt = ".zip",
            FileName = "capri-skin-template.zip",
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FileName)) return;
        try
        {
            AvatarSkinManager.ExportSkinTemplateZip(dlg.FileName);
            SettingsStatusText.Text = UiStrings.F("Settings.SkinTemplateSaved", Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusSaveError", ex.Message);
        }
    }

    private static readonly string[] DefaultVisionModels =
    [
        "gemini-3.5-flash-lite",
        "gemini-3-flash",
        "gemini-2.5-flash-lite",
        "gemini-2.5-flash",
    ];

    private static readonly string[] VisionModelNoiseFragments =
    [
        "embedding",
        "aqa",
        "imagen",
        "veo",
        "tts",
        "audio",
        "robotics",
        "computer-use",
        "deep-research",
        "gemma",
        "learnlm",
        "gemini-1.",
        "gemini-pro-vision",
        "bisect",
    ];

    private void PopulateVisionModelChoices(string? preferredModel)
    {
        VisionModelBox.Items.Clear();
        foreach (var m in DefaultVisionModels)
        {
            VisionModelBox.Items.Add(m);
        }
        var target = !string.IsNullOrWhiteSpace(preferredModel)
            ? preferredModel.Trim()
            : DefaultVisionModels[0];
        if (!VisionModelBox.Items.Contains(target))
        {
            VisionModelBox.Items.Insert(0, target);
        }
        VisionModelBox.Text = target;
    }

    private void OnToggleHostAdvancedClick(object sender, RoutedEventArgs e)
    {
        bool open = HostAdvancedPanel.Visibility != Visibility.Visible;
        HostAdvancedPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        HostAdvancedChevron.Text = open ? "▾" : "▸";
    }

    private async void OnRefreshVisionModelsClick(object sender, RoutedEventArgs e)
    {
        var apiKey = ReadSavedProviderKeyFromEnv("gemini") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            SettingsStatusText.Text = UiStrings.T("Settings.ModelsNeedKey");
            return;
        }
        RefreshVisionModelsBtn.IsEnabled = false;
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            using var req = new System.Net.Http.HttpRequestMessage(
                System.Net.Http.HttpMethod.Get,
                "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000");
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
            using var resp = await http.SendAsync(req).ConfigureAwait(true);
            if (!resp.IsSuccessStatusCode)
            {
                SettingsStatusText.Text = UiStrings.F("Settings.ModelsRefreshErr", $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                return;
            }
            var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(true);
            using var doc = JsonDocument.Parse(json);
            var ids = new List<string>();
            if (doc.RootElement.TryGetProperty("models", out var modelsArr) && modelsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in modelsArr.EnumerateArray())
                {
                    if (!item.TryGetProperty("name", out var nameP) || nameP.ValueKind != JsonValueKind.String) continue;
                    var id = (nameP.GetString() ?? string.Empty).Trim();
                    if (id.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                    {
                        id = id["models/".Length..];
                    }
                    if (!id.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase)) continue;
                    if (VisionModelNoiseFragments.Any(noise => id.Contains(noise, StringComparison.OrdinalIgnoreCase))) continue;

                    // Keep only models that support generateContent when metadata is present
                    if (item.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array)
                    {
                        bool canGenerate = false;
                        foreach (var m in methods.EnumerateArray())
                        {
                            if (string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
                            {
                                canGenerate = true;
                                break;
                            }
                        }
                        if (!canGenerate) continue;
                    }

                    // Prefer fast/affordable Vision tiers (flash-lite, flash, helium, pro)
                    if (id.Contains("flash", StringComparison.OrdinalIgnoreCase)
                        || id.Contains("helium", StringComparison.OrdinalIgnoreCase)
                        || id.Contains("pro", StringComparison.OrdinalIgnoreCase))
                    {
                        ids.Add(id);
                    }
                }
            }
            var sorted = ids.Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(x => x.Contains("flash-lite", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x => x.Contains("flash", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (sorted.Count > 0)
            {
                var current = VisionModelBox.Text;
                VisionModelBox.Items.Clear();
                foreach (var id in sorted)
                {
                    VisionModelBox.Items.Add(id);
                }
                VisionModelBox.Text = !string.IsNullOrWhiteSpace(current) ? current : sorted[0];
                SettingsStatusText.Text = UiStrings.F("Settings.ModelsRefreshed", sorted.Count);
            }
            else
            {
                SettingsStatusText.Text = UiStrings.F("Settings.ModelsRefreshed", 0);
            }
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.ModelsRefreshErr", ex.Message);
        }
        finally
        {
            RefreshVisionModelsBtn.IsEnabled = true;
        }
    }

    private void OnToggleResetZoneClick(object sender, RoutedEventArgs e)
    {
        bool open = ResetZoneGrid.Visibility != Visibility.Visible;
        ResetZoneGrid.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ResetZoneChevron.Text = open ? "▾" : "▸";
    }

    private readonly Dictionary<string, bool> _llmProviderKeysSet = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _secretHints = new(StringComparer.OrdinalIgnoreCase);

    private void UpdateLlmKeyBadgeForSelectedProvider()
    {
        var selected = ReadComboValue(LlmProviderCombo, _settingsSnap.LlmProvider);
        if (_llmProviderKeysSet.TryGetValue(selected, out var isSet))
        {
            LlmKeySetBadge.Visibility = isSet ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateManageKeysButtonLabel()
    {
        if (ManageKeysButton is null) return;
        int count = _secretHints.Values.Count(v => !string.IsNullOrWhiteSpace(v));
        ManageKeysButton.Content = count > 0
            ? UiStrings.F("Settings.ManageKeysCount", count)
            : UiStrings.T("Settings.ManageKeysBtn");
    }

    private void ApplySecretBadgesFromConfig(JsonElement result)
    {
        static bool ReadBool(JsonElement obj, string key) =>
            obj.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.True;

        if (result.TryGetProperty("secrets_hints", out var hintsEl) && hintsEl.ValueKind == JsonValueKind.Object)
        {
            _secretHints.Clear();
            foreach (var prop in hintsEl.EnumerateObject())
            {
                _secretHints[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }
            UpdateManageKeysButtonLabel();
        }

        if (result.TryGetProperty("secrets_configured", out var sec) && sec.ValueKind == JsonValueKind.Object)
        {
            if (sec.TryGetProperty("llm_providers", out var lp) && lp.ValueKind == JsonValueKind.Object)
            {
                _llmProviderKeysSet.Clear();
                foreach (var prop in lp.EnumerateObject())
                {
                    _llmProviderKeysSet[prop.Name] = prop.Value.ValueKind == JsonValueKind.True;
                }
            }

            var selectedProvider = ReadComboValue(LlmProviderCombo, _settingsSnap.LlmProvider);
            bool llmIsSet = _llmProviderKeysSet.TryGetValue(selectedProvider, out var provSet)
                ? provSet
                : ReadBool(sec, "llm");
            LlmKeySetBadge.Visibility = llmIsSet ? Visibility.Visible : Visibility.Collapsed;
            GeminiKeySetBadge.Visibility = ReadBool(sec, "gemini") ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnManageApiKeysClick(object sender, RoutedEventArgs e)
    {
        if (!_brain.IsConnected)
        {
            SettingsStatusText.Text = UiStrings.T("Hub.StatusBrainOffline");
            return;
        }

        try
        {
            var dlg = new ApiKeysWindow(_brain, _secretHints)
            {
                Owner = this,
            };
            dlg.ShowDialog();
            if (dlg.LastSecretsResult.HasValue)
            {
                ApplySecretBadgesFromConfig(dlg.LastSecretsResult.Value);
            }
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.KeyClearErr", ex.Message);
        }
    }

    private void OnLlmTempSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_applyingSettingsUi || LlmTempBox is null) return;
        LlmTempBox.Text = e.NewValue.ToString("0.00", CultureInfo.InvariantCulture);
        if (IsLoaded && SettingsStatusText is not null)
        {
            SettingsStatusText.Text = UiStrings.T("Settings.StatusUnsaved");
        }
    }

    private void OnLlmMaxTokensSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_applyingSettingsUi || LlmMaxTokensBox is null) return;
        LlmMaxTokensBox.Text = ((int)Math.Round(e.NewValue)).ToString(CultureInfo.InvariantCulture);
        if (IsLoaded && SettingsStatusText is not null)
        {
            SettingsStatusText.Text = UiStrings.T("Settings.StatusUnsaved");
        }
    }

    private void OnLlmProviderSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSettingsUi || !IsLoaded) return;
        if (SettingsStatusText is not null)
        {
            SettingsStatusText.Text = UiStrings.T("Settings.StatusUnsaved");
        }
        var provider = ReadComboValue(LlmProviderCombo, string.Empty);
        UpdateLlmKeyBadgeForSelectedProvider();
        if (string.IsNullOrWhiteSpace(provider) || string.Equals(provider, "custom", StringComparison.OrdinalIgnoreCase))
        {
            LlmModelBox.Items.Clear();
            return;
        }
        if (SettingsProviderPresets.TryGetValue(provider, out var preset))
        {
            LlmBaseUrlBox.Text = preset.BaseUrl;
            PopulateLlmModelChoices(provider, null);
        }
    }

    private static string? ReadSavedProviderKeyFromEnv(string provider)
    {
        var envKey = provider.Trim().ToLowerInvariant() switch
        {
            "deepseek" => "DEEPSEEK_API_KEY",
            "groq" => "GROQ_API_KEY",
            "gemini" => "GEMINI_API_KEY",
            "openrouter" => "OPENROUTER_API_KEY",
            "openai" => "OPENAI_API_KEY",
            "sambanova" => "SAMBANOVA_API_KEY",
            "ollama" => "OLLAMA_API_KEY",
            "lmstudio" => "LMSTUDIO_API_KEY",
            _ => "CAPRI_API_KEY",
        };
        try
        {
            var cfgDir = Environment.GetEnvironmentVariable("CAPRI_CONFIG_DIR");
            if (string.IsNullOrWhiteSpace(cfgDir))
            {
                cfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Capri");
            }
            var envFile = Path.Combine(cfgDir, ".env");
            if (File.Exists(envFile))
            {
                foreach (var raw in File.ReadLines(envFile))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith('#')) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    if (string.Equals(line[..eq].Trim(), envKey, StringComparison.OrdinalIgnoreCase))
                    {
                        var val = line[(eq + 1)..].Trim().Trim('"', '\'');
                        if (!string.IsNullOrEmpty(val)) return val;
                    }
                }
            }
            var procEnv = Environment.GetEnvironmentVariable(envKey);
            if (!string.IsNullOrWhiteSpace(procEnv)) return procEnv.Trim();
        }
        catch
        {
        }
        return null;
    }

    private async void OnRefreshModelsClick(object sender, RoutedEventArgs e)
    {
        var baseUrl = (LlmBaseUrlBox.Text ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var parsedUri))
        {
            return;
        }
        RefreshModelsBtn.IsEnabled = false;
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            var provider = ReadComboValue(LlmProviderCombo, string.Empty);
            var apiKey = LlmApiKeyBox.Password.Trim();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                bool isSafeTransport = string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    || parsedUri.IsLoopback;
                bool hostMatchesPreset = !SettingsProviderPresets.TryGetValue(provider, out var presetInfo)
                    || (Uri.TryCreate(presetInfo.BaseUrl, UriKind.Absolute, out var presetUri)
                        && string.Equals(parsedUri.Host, presetUri.Host, StringComparison.OrdinalIgnoreCase));
                if (isSafeTransport && hostMatchesPreset)
                {
                    apiKey = ReadSavedProviderKeyFromEnv(provider) ?? string.Empty;
                }
            }
            bool isCloudProvider = !parsedUri.IsLoopback
                && !string.Equals(provider, "ollama", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(provider, "lmstudio", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(provider, "local", StringComparison.OrdinalIgnoreCase);
            if (isCloudProvider && string.IsNullOrWhiteSpace(apiKey))
            {
                SettingsStatusText.Text = UiStrings.T("Settings.ModelsNeedKey");
                return;
            }
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                http.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            }
            var modelsUrl = baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                || baseUrl.EndsWith("/openai", StringComparison.OrdinalIgnoreCase)
                ? $"{baseUrl}/models"
                : $"{baseUrl}/v1/models";
            using var resp = await http.GetAsync(modelsUrl).ConfigureAwait(true);
            string json;
            if (!resp.IsSuccessStatusCode
                && parsedUri.Host.Equals("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(apiKey))
            {
                // Native Gemini /v1beta/models treats Authorization: Bearer as OAuth2 and returns 401 for API keys
                http.DefaultRequestHeaders.Authorization = null;
                using var gemReq = new System.Net.Http.HttpRequestMessage(
                    System.Net.Http.HttpMethod.Get,
                    "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000");
                gemReq.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
                using var gemResp = await http.SendAsync(gemReq).ConfigureAwait(true);
                if (!gemResp.IsSuccessStatusCode)
                {
                    SettingsStatusText.Text = UiStrings.F("Settings.ModelsRefreshErr", $"HTTP {(int)gemResp.StatusCode} {gemResp.ReasonPhrase}");
                    return;
                }
                json = await gemResp.Content.ReadAsStringAsync().ConfigureAwait(true);
            }
            else if (!resp.IsSuccessStatusCode)
            {
                SettingsStatusText.Text = UiStrings.F("Settings.ModelsRefreshErr", $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                return;
            }
            else
            {
                json = await resp.Content.ReadAsStringAsync().ConfigureAwait(true);
            }
            using var doc = JsonDocument.Parse(json);
            var ids = new List<string>();
            if (doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in dataArr.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idP) && idP.ValueKind == JsonValueKind.String)
                    {
                        var id = (idP.GetString() ?? string.Empty).Trim();
                        if (id.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                        {
                            id = id["models/".Length..];
                        }
                        if (!string.IsNullOrEmpty(id)) ids.Add(id);
                    }
                }
            }
            else if (doc.RootElement.TryGetProperty("models", out var modelsArr) && modelsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in modelsArr.EnumerateArray())
                {
                    if (item.TryGetProperty("name", out var nameP) && nameP.ValueKind == JsonValueKind.String)
                    {
                        var id = (nameP.GetString() ?? string.Empty).Trim();
                        if (id.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                        {
                            id = id["models/".Length..];
                        }
                        if (!string.IsNullOrEmpty(id)) ids.Add(id);
                    }
                }
            }
            if (ids.Count > 0)
            {
                var current = LlmModelBox.Text;
                LlmModelBox.Items.Clear();
                foreach (var id in ids.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    LlmModelBox.Items.Add(id);
                }
                LlmModelBox.Text = !string.IsNullOrWhiteSpace(current) ? current : ids[0];
                SettingsStatusText.Text = UiStrings.F("Settings.ModelsRefreshed", ids.Count);
            }
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.ModelsRefreshErr", ex.Message);
        }
        finally
        {
            RefreshModelsBtn.IsEnabled = true;
        }
    }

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
            if (cfgResp.Result.TryGetProperty("piper_ru_ready", out var pruP)
                && (pruP.ValueKind == JsonValueKind.True || pruP.ValueKind == JsonValueKind.False))
            {
                _piperRuReady = pruP.GetBoolean();
            }
            if (cfgResp.Result.TryGetProperty("piper_en_ready", out var penP)
                && (penP.ValueKind == JsonValueKind.True || penP.ValueKind == JsonValueKind.False))
            {
                _piperEnReady = penP.GetBoolean();
            }
            if (cfgResp.Result.TryGetProperty("continuous_voice_active", out var cvaP)
                && (cvaP.ValueKind == JsonValueKind.True || cvaP.ValueKind == JsonValueKind.False))
            {
                _continuousVoiceActive = cvaP.GetBoolean();
            }
            ApplySecretBadgesFromConfig(cfgResp.Result);
            ApplyMcpSnapshotToHub(cfgResp.Result);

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
                await SyncAvatarConfigWithRetryAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private async Task SyncAvatarConfigWithRetryAsync()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                bool ok = await _avatar.SendConfigSyncAsync(
                    avatarLayer: _settingsSnap.AvatarLayer,
                    uiLanguage: _settingsSnap.UiLanguage,
                    companionMode: _settingsSnap.CompanionMode,
                    physicsEnabled: _settingsSnap.PhysicsEnabled,
                    gameModeEnabled: _settingsSnap.GameModeEnabled,
                    reducedMotion: _settingsSnap.ReducedMotion,
                    autoAvatarPoses: _settingsSnap.AutoAvatarPoses,
                    autonomousLifeEnabled: _settingsSnap.AutonomousLife,
                    avatarSize: _settingsSnap.AvatarSize,
                    avatarSkin: _settingsSnap.AvatarSkin).ConfigureAwait(true);
                if (ok) return;
            }
            catch
            {
            }
            if (attempt < 2)
            {
                await Task.Delay(250).ConfigureAwait(true);
            }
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
        _applyingSettingsUi = true;
        try
        {
            SelectComboValue(LlmProviderCombo, snap.LlmProvider);
            UpdateLlmKeyBadgeForSelectedProvider();
            LlmBaseUrlBox.Text = snap.LlmBaseUrl;
            PopulateLlmModelChoices(snap.LlmProvider, snap.LlmModel);
            LlmTempBox.Text = snap.LlmTemperature.ToString(CultureInfo.InvariantCulture);
            LlmMaxTokensBox.Text = snap.LlmMaxTokens.ToString(CultureInfo.InvariantCulture);
            if (LlmTempSlider is not null) LlmTempSlider.Value = Math.Clamp(snap.LlmTemperature, 0.0, 2.0);
            if (LlmMaxTokensSlider is not null) LlmMaxTokensSlider.Value = Math.Clamp(snap.LlmMaxTokens, 256, 8192);

        TtsEnabledCheck.IsChecked = snap.TtsEnabled;
        SelectComboValue(TtsEngineCombo, snap.TtsEngine);
        SelectComboValue(SttModeCombo, snap.SttMode);
        SelectComboValue(SttLangCombo, snap.SttLanguage);
        WakeWordCheck.IsChecked = snap.WakeWordEnabled;
        BargeInCheck.IsChecked = snap.BargeInEnabled;

        VisionEnabledCheck.IsChecked = snap.VisionEnabled;
        SelectComboValue(VisionProviderCombo, snap.VisionProvider);
        PopulateVisionModelChoices(snap.VisionModel);
        CompanionNameBox.Text = snap.CompanionName;
        UserNameBox.Text = snap.UserName;
        SelectComboValue(CompanionModeCombo, snap.CompanionMode);
        ProactiveCheck.IsChecked = snap.ProactiveEnabled;
        CareCheckInsCheck.IsChecked = snap.CareCheckInsEnabled;

        SelectComboValue(UiLangCombo, snap.UiLanguage);
        SelectComboValue(PolicyCombo, snap.ToolPolicy);
        SelectComboValue(AvatarLayerCombo, snap.AvatarLayer);
        SelectComboValue(AvatarSizeCombo, $"{snap.AvatarSize}%");
        PopulateAvatarSkinsCombo(snap.AvatarSkin);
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
        UiSoundsCheck.IsChecked = _sidecar.UiSoundsEnabled;
        Services.UiSoundEffects.Enabled = _sidecar.UiSoundsEnabled;
        }
        finally
        {
            _applyingSettingsUi = false;
        }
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
            _settingsSnap.CareCheckInsEnabled = CareCheckInsCheck.IsChecked == true;

            _settingsSnap.UiLanguage = ReadComboValue(UiLangCombo, _settingsSnap.UiLanguage);
            _settingsSnap.ToolPolicy = ReadComboValue(PolicyCombo, _settingsSnap.ToolPolicy);
            _settingsSnap.AvatarLayer = ReadComboValue(AvatarLayerCombo, _settingsSnap.AvatarLayer);
            var rawSizeStr = ReadComboValue(AvatarSizeCombo, $"{_settingsSnap.AvatarSize}%").TrimEnd('%');
            if (int.TryParse(rawSizeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSize))
                _settingsSnap.AvatarSize = Math.Clamp(parsedSize, 75, 125);
            _settingsSnap.AvatarSkin = AvatarSkinManager.SanitizeSkinId(ReadComboValue(AvatarSkinCombo, _settingsSnap.AvatarSkin));
            _settingsSnap.AllowShellReadOnly = AllowReadShellCheck.IsChecked == true;
            _settingsSnap.PhysicsEnabled = PhysicsCheck.IsChecked == true;
            _settingsSnap.GameModeEnabled = GameModeCheck.IsChecked == true;
            _settingsSnap.ReducedMotion = ReducedMotionCheck.IsChecked == true;
            _settingsSnap.AutoAvatarPoses = AutoPosesCheck.IsChecked == true;
            _settingsSnap.AutonomousLife = AutonomousCheck.IsChecked == true;

            var updResp = await _brain.UpdateConfigAsync(ConfigPatchBuilder.BuildPatch(_settingsSnap)).ConfigureAwait(true);
            if (updResp.Result.TryGetProperty("config", out var updatedCfg))
            {
                _settingsSnap = ConfigPatchBuilder.FromBrainConfig(updatedCfg);
            }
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

            JsonElement? lastSecretResult = null;
            var llmKey = LlmApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(llmKey))
            {
                lastSecretResult = (await _brain.SetSecretAsync(ConfigPatchBuilder.ProviderSecretKey(_settingsSnap.LlmProvider), llmKey).ConfigureAwait(true)).Result;
                LlmApiKeyBox.Clear();
            }

            if (lastSecretResult.HasValue)
            {
                ApplySecretBadgesFromConfig(lastSecretResult.Value);
            }

            _sidecar.ThemeBackdrop = ReadComboValue(BackdropCombo, _sidecar.ThemeBackdrop);
            if (int.TryParse(HeartbeatBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hb))
                _sidecar.HeartbeatMs = Math.Clamp(hb, 1000, 60_000);
            _sidecar.OpenCyberdeckOnStartup = OpenDeckOnStartupCheck.IsChecked == true;
            _sidecar.GlobalHotkeysEnabled = GlobalHotkeysCheck.IsChecked == true;
            _sidecar.StartMinimized = !_sidecar.OpenCyberdeckOnStartup;
            _sidecar.AutoStartAvatar = AutoAvatarCheck.IsChecked == true;
            _sidecar.UiSoundsEnabled = UiSoundsCheck.IsChecked == true;
            Services.UiSoundEffects.Enabled = _sidecar.UiSoundsEnabled;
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
                autonomousLifeEnabled: _settingsSnap.AutonomousLife,
                avatarSize: _settingsSnap.AvatarSize,
                avatarSkin: _settingsSnap.AvatarSkin).ConfigureAwait(true);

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
