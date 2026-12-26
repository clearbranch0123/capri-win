using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Localization;

namespace Capri.Desktop;

public partial class OnboardingWizardWindow : Window
{
    private enum ProbeUiState
    {
        Scanning,
        LocalFound,
        NoLocalFound,
    }

    private enum VerifyUiKind
    {
        None,
        LocalSelected,
        Verifying,
        SaveFailed,
        ResultCode,
    }

    private static readonly SolidColorBrush MutedBrush = new(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
    private static readonly SolidColorBrush OkBrush = new(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0));
    private static readonly SolidColorBrush ErrBrush = new(System.Windows.Media.Color.FromRgb(0xFF, 0x5A, 0x7E));
    private static readonly SolidColorBrush ActiveLangBorder = new(System.Windows.Media.Color.FromRgb(0xFF, 0x2A, 0x6D));
    private static readonly SolidColorBrush IdleLangBorder = new(System.Windows.Media.Color.FromRgb(0x2D, 0x31, 0x52));

    private readonly BrainIpcClient _brain;
    private readonly Action<string> _onLanguageChanged;
    private readonly List<string> _ollamaModels = new();
    private readonly List<string> _lmStudioModels = new();
    private bool _busy;
    private ProbeUiState _probeState = ProbeUiState.Scanning;
    private VerifyUiKind _verifyKind = VerifyUiKind.None;
    private bool _verifyOk;
    private string _verifyCode = string.Empty;
    private string _verifyProvider = string.Empty;
    private string _verifyModel = string.Empty;
    private int _verifyLatencyMs;
    private int _verifyHttpStatus;

    // Synchronized 1:1 with PROVIDER_DEFAULTS in capri/core/config.py
    public static readonly IReadOnlyDictionary<string, (string BaseUrl, string DefaultModel, string SecretKey)> ProviderPresets =
        new Dictionary<string, (string BaseUrl, string DefaultModel, string SecretKey)>(StringComparer.OrdinalIgnoreCase)
        {
            ["deepseek"] = ("https://api.deepseek.com", "deepseek-flash", "DEEPSEEK_API_KEY"),
            ["groq"] = ("https://api.groq.com/openai/v1", "openai/gpt-oss-120b", "GROQ_API_KEY"),
            ["gemini"] = ("https://generativelanguage.googleapis.com/v1beta/openai/", "gemini-2.5-flash", "GEMINI_API_KEY"),
            ["openrouter"] = ("https://openrouter.ai/api/v1", "deepseek/deepseek-chat", "OPENROUTER_API_KEY"),
            ["openai"] = ("https://api.openai.com/v1", "gpt-4o-mini", "OPENAI_API_KEY"),
            ["sambanova"] = ("https://api.sambanova.ai/v1", "Meta-Llama-3.3-70B-Instruct", "SAMBANOVA_API_KEY"),
            ["ollama"] = ("http://127.0.0.1:11434/v1", "llama3.2", "OLLAMA_API_KEY"),
            ["lmstudio"] = ("http://127.0.0.1:1234/v1", "local-model", "LMSTUDIO_API_KEY"),
            ["local"] = ("http://127.0.0.1:8080/v1", "local-model", "LOCAL_LLM_API_KEY"),
        };

    public bool Saved { get; private set; }

    public OnboardingWizardWindow(BrainIpcClient brain, Action<string> onLanguageChanged)
    {
        _brain = brain;
        _onLanguageChanged = onLanguageChanged;
        InitializeComponent();
        SelectProvider("deepseek");
        RefreshLocalizedDynamicTexts();
        Loaded += async (_, _) => await RunProbeAsync().ConfigureAwait(true);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_busy)
        {
            e.Handled = true;
            OnSkipClick(sender, new RoutedEventArgs());
        }
    }

    private void OnApiKeyChanged(object sender, RoutedEventArgs e)
    {
        if (ApiKeyPlaceholder is not null)
        {
            ApiKeyPlaceholder.Visibility = string.IsNullOrEmpty(ApiKeyBox.Password)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        VerifyBtn.IsEnabled = !busy;
        FinishBtn.IsEnabled = !busy;
        SkipBtn.IsEnabled = !busy;
        CloseWizardBtn.IsEnabled = !busy;
        RescanBtn.IsEnabled = !busy;
        UseOllamaBtn.IsEnabled = !busy;
        UseLmStudioBtn.IsEnabled = !busy;
        ProviderCombo.IsEnabled = !busy;
        ModelBox.IsEnabled = !busy;
        ApiKeyBox.IsEnabled = !busy;
        LangRuBtn.IsEnabled = !busy;
        LangEnBtn.IsEnabled = !busy;
    }

    private void RefreshLocalizedDynamicTexts()
    {
        bool isRu = string.Equals(UiStrings.CurrentLanguage, "ru", StringComparison.OrdinalIgnoreCase);
        LangRuBtn.BorderBrush = isRu ? ActiveLangBorder : IdleLangBorder;
        LangEnBtn.BorderBrush = !isRu ? ActiveLangBorder : IdleLangBorder;

        LocalProbeStatus.Text = _probeState switch
        {
            ProbeUiState.Scanning => UiStrings.T("Wizard.Scanning"),
            ProbeUiState.LocalFound => UiStrings.T("Wizard.LocalFound"),
            _ => UiStrings.T("Wizard.NoLocalFound"),
        };

        switch (_verifyKind)
        {
            case VerifyUiKind.None:
                VerifyStatusText.Text = string.Empty;
                VerifyStatusText.Foreground = MutedBrush;
                break;
            case VerifyUiKind.LocalSelected:
                VerifyStatusText.Text = UiStrings.T("Wizard.LocalSelected");
                VerifyStatusText.Foreground = OkBrush;
                break;
            case VerifyUiKind.Verifying:
                VerifyStatusText.Text = UiStrings.T("Wizard.Verifying");
                VerifyStatusText.Foreground = MutedBrush;
                break;
            case VerifyUiKind.SaveFailed:
                VerifyStatusText.Text = UiStrings.T("Wizard.SaveFailed");
                VerifyStatusText.Foreground = ErrBrush;
                break;
            case VerifyUiKind.ResultCode:
                VerifyStatusText.Text = FormatVerifyResultMessage();
                VerifyStatusText.Foreground = _verifyOk ? OkBrush : ErrBrush;
                break;
        }
    }

    private string FormatVerifyResultMessage() =>
        _verifyCode switch
        {
            "connected" => UiStrings.F("Wizard.VerifyConnected", _verifyProvider, _verifyLatencyMs),
            "verified_chat" => UiStrings.F("Wizard.VerifyChatOk", _verifyProvider, _verifyModel, _verifyLatencyMs),
            "auth_failed" => UiStrings.F("Wizard.VerifyAuthFailed", _verifyHttpStatus > 0 ? _verifyHttpStatus : 401),
            "http_error" => UiStrings.F("Wizard.VerifyHttpError", _verifyHttpStatus > 0 ? _verifyHttpStatus : 500),
            "timeout" => UiStrings.T("Wizard.VerifyTimeout"),
            "connect_error" => UiStrings.T("Wizard.VerifyConnectError"),
            "dns_error" => UiStrings.T("Wizard.VerifyDnsError"),
            "invalid_url" => UiStrings.T("Wizard.VerifyInvalidUrl"),
            _ => UiStrings.T("Wizard.VerifyFailed"),
        };

    private void OnDragAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            try { DragMove(); } catch { }
        }
    }

    private void OnLangClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (sender is System.Windows.Controls.Button { Tag: string lang })
        {
            _onLanguageChanged(lang);
            RefreshLocalizedDynamicTexts();
        }
    }

    private string SelectedProvider()
    {
        if (ProviderCombo.SelectedItem is ComboBoxItem item && item.Content is string s)
        {
            return s.Trim().ToLowerInvariant();
        }
        return "deepseek";
    }

    private void SelectProvider(string provider)
    {
        foreach (var item in ProviderCombo.Items)
        {
            if (item is ComboBoxItem cbi && string.Equals(cbi.Content?.ToString(), provider, StringComparison.OrdinalIgnoreCase))
            {
                ProviderCombo.SelectedItem = cbi;
                break;
            }
        }
        RefreshModelChoices(provider);
    }

    private void OnProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshModelChoices(SelectedProvider());
    }

    private void RefreshModelChoices(string provider)
    {
        if (ModelBox is null || ApiKeyPanel is null) return;
        bool isLocal = provider is "ollama" or "lmstudio" or "local";
        ApiKeyPanel.Visibility = isLocal ? Visibility.Collapsed : Visibility.Visible;

        if (provider == "ollama" && _ollamaModels.Count > 0)
        {
            ModelBox.Text = _ollamaModels[0];
        }
        else if (provider == "lmstudio" && _lmStudioModels.Count > 0)
        {
            ModelBox.Text = _lmStudioModels[0];
        }
        else if (ProviderPresets.TryGetValue(provider, out var preset))
        {
            ModelBox.Text = preset.DefaultModel;
        }
    }

    private async Task RunProbeAsync()
    {
        if (_busy) return;
        SetBusy(true);
        _probeState = ProbeUiState.Scanning;
        RefreshLocalizedDynamicTexts();
        LocalQuickButtonsPanel.Visibility = Visibility.Collapsed;
        UseOllamaBtn.Visibility = Visibility.Collapsed;
        UseLmStudioBtn.Visibility = Visibility.Collapsed;
        _ollamaModels.Clear();
        _lmStudioModels.Clear();

        try
        {
            var resp = await _brain.ProbeOnboardingAsync().ConfigureAwait(true);
            if (!resp.Ok || resp.Result.ValueKind != JsonValueKind.Object)
            {
                _probeState = ProbeUiState.NoLocalFound;
                RefreshLocalizedDynamicTexts();
                return;
            }

            bool hasOllama = ParseLocalEntry(resp.Result, "ollama", _ollamaModels);
            bool hasLm = ParseLocalEntry(resp.Result, "lmstudio", _lmStudioModels);

            if (hasOllama)
            {
                UseOllamaBtn.Content = _ollamaModels.Count > 0
                    ? $"Ollama ({_ollamaModels.Count})"
                    : "Ollama";
                UseOllamaBtn.Visibility = Visibility.Visible;
            }
            if (hasLm)
            {
                UseLmStudioBtn.Content = _lmStudioModels.Count > 0
                    ? $"LM Studio ({_lmStudioModels.Count})"
                    : "LM Studio";
                UseLmStudioBtn.Visibility = Visibility.Visible;
            }

            if (hasOllama || hasLm)
            {
                LocalQuickButtonsPanel.Visibility = Visibility.Visible;
                _probeState = ProbeUiState.LocalFound;
            }
            else
            {
                _probeState = ProbeUiState.NoLocalFound;
            }
            RefreshLocalizedDynamicTexts();

            if (resp.Result.TryGetProperty("current_provider", out var cp) && cp.ValueKind == JsonValueKind.String)
            {
                var prov = cp.GetString();
                if (!string.IsNullOrWhiteSpace(prov)) SelectProvider(prov);
            }
            if (resp.Result.TryGetProperty("current_model", out var cm) && cm.ValueKind == JsonValueKind.String)
            {
                var mdl = cm.GetString();
                if (!string.IsNullOrWhiteSpace(mdl)) ModelBox.Text = mdl;
            }
        }
        catch
        {
            _probeState = ProbeUiState.NoLocalFound;
            RefreshLocalizedDynamicTexts();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static bool ParseLocalEntry(JsonElement root, string propName, List<string> targetModels)
    {
        if (!root.TryGetProperty(propName, out var obj) || obj.ValueKind != JsonValueKind.Object) return false;
        bool avail = obj.TryGetProperty("available", out var av) && av.ValueKind == JsonValueKind.True;
        if (obj.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var s = item.GetString();
                if (!string.IsNullOrWhiteSpace(s)) targetModels.Add(s);
            }
        }
        return avail;
    }

    private async void OnRescanClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        await RunProbeAsync().ConfigureAwait(true);
    }

    private void OnUseOllamaClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SelectProvider("ollama");
        _verifyKind = VerifyUiKind.LocalSelected;
        RefreshLocalizedDynamicTexts();
    }

    private void OnUseLmStudioClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SelectProvider("lmstudio");
        _verifyKind = VerifyUiKind.LocalSelected;
        RefreshLocalizedDynamicTexts();
    }

    private async void OnVerifyClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        _verifyKind = VerifyUiKind.Verifying;
        RefreshLocalizedDynamicTexts();

        try
        {
            var prov = SelectedProvider();
            if (!ProviderPresets.TryGetValue(prov, out var preset))
            {
                preset = (BaseUrl: "", DefaultModel: "", SecretKey: "");
            }
            var model = (ModelBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(model)) model = preset.DefaultModel;

            var resp = await _brain.VerifyOnboardingAsync(
                provider: prov,
                baseUrl: preset.BaseUrl,
                model: model,
                apiKey: ApiKeyBox.Password).ConfigureAwait(true);

            _verifyOk = resp.Ok
                && resp.Result.ValueKind == JsonValueKind.Object
                && resp.Result.TryGetProperty("ok", out var okProp)
                && okProp.ValueKind == JsonValueKind.True;
            _verifyCode = resp.Result.ValueKind == JsonValueKind.Object
                && resp.Result.TryGetProperty("code", out var cp)
                && cp.ValueKind == JsonValueKind.String
                ? cp.GetString() ?? "failed"
                : (_verifyOk ? "connected" : "failed");
            _verifyProvider = prov;
            _verifyModel = model;
            _verifyLatencyMs = resp.Result.ValueKind == JsonValueKind.Object
                && resp.Result.TryGetProperty("latency_ms", out var lp)
                && lp.TryGetInt32(out var ms)
                ? ms
                : 0;
            _verifyHttpStatus = resp.Result.ValueKind == JsonValueKind.Object
                && resp.Result.TryGetProperty("http_status", out var hp)
                && hp.TryGetInt32(out var hs)
                ? hs
                : 0;
            _verifyKind = VerifyUiKind.ResultCode;
            RefreshLocalizedDynamicTexts();
        }
        catch
        {
            _verifyOk = false;
            _verifyCode = "failed";
            _verifyKind = VerifyUiKind.ResultCode;
            RefreshLocalizedDynamicTexts();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnFinishClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);

        try
        {
            var prov = SelectedProvider();
            if (!ProviderPresets.TryGetValue(prov, out var preset))
            {
                preset = (BaseUrl: "https://api.deepseek.com", DefaultModel: "deepseek-flash", SecretKey: "DEEPSEEK_API_KEY");
            }
            var model = (ModelBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(model)) model = preset.DefaultModel;

            if (!string.IsNullOrWhiteSpace(ApiKeyBox.Password) && !string.IsNullOrWhiteSpace(preset.SecretKey))
            {
                var secResp = await _brain.SetSecretAsync(preset.SecretKey, ApiKeyBox.Password.Trim()).ConfigureAwait(true);
                if (!secResp.Ok)
                {
                    throw new InvalidOperationException("Failed to save API key");
                }
            }

            var cfgResp = await _brain.UpdateConfigAsync(new Dictionary<string, object?>
            {
                ["llm"] = new Dictionary<string, object?>
                {
                    ["provider"] = prov,
                    ["base_url"] = preset.BaseUrl,
                    ["model"] = model,
                },
                ["ui"] = new Dictionary<string, object?>
                {
                    ["language"] = UiStrings.CurrentLanguage,
                },
            }).ConfigureAwait(true);
            if (!cfgResp.Ok)
            {
                throw new InvalidOperationException("Failed to save configuration");
            }

            Saved = true;
            SetBusy(false);
            DialogResult = true;
            Close();
        }
        catch
        {
            _verifyKind = VerifyUiKind.SaveFailed;
            SetBusy(false);
            RefreshLocalizedDynamicTexts();
        }
    }

    private void OnSkipClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Saved = false;
        DialogResult = false;
        Close();
    }
}
