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
    private readonly BrainIpcClient _brain;
    private readonly Action<string> _onLanguageChanged;
    private readonly List<string> _ollamaModels = new();
    private readonly List<string> _lmStudioModels = new();
    private bool _busy;

    private static readonly Dictionary<string, (string BaseUrl, string DefaultModel, string SecretKey)> ProviderPresets =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["deepseek"] = ("https://api.deepseek.com", "deepseek-chat", "DEEPSEEK_API_KEY"),
            ["groq"] = ("https://api.groq.com/openai/v1", "llama-3.3-70b-versatile", "GROQ_API_KEY"),
            ["gemini"] = ("https://generativelanguage.googleapis.com/v1beta/openai/", "gemini-2.5-flash", "GEMINI_API_KEY"),
            ["openrouter"] = ("https://openrouter.ai/api/v1", "deepseek/deepseek-chat", "OPENROUTER_API_KEY"),
            ["openai"] = ("https://api.openai.com/v1", "gpt-4o-mini", "OPENAI_API_KEY"),
            ["sambanova"] = ("https://api.sambanova.ai/v1", "Meta-Llama-3.3-70B-Instruct", "SAMBANOVA_API_KEY"),
            ["ollama"] = ("http://127.0.0.1:11434/v1", "qwen2.5:7b", "OLLAMA_API_KEY"),
            ["lmstudio"] = ("http://127.0.0.1:1234/v1", "local-model", "LMSTUDIO_API_KEY"),
        };

    public bool Saved { get; private set; }

    public OnboardingWizardWindow(BrainIpcClient brain, Action<string> onLanguageChanged)
    {
        _brain = brain;
        _onLanguageChanged = onLanguageChanged;
        InitializeComponent();
        SelectProvider("deepseek");
        Loaded += async (_, _) => await RunProbeAsync().ConfigureAwait(true);
    }

    private void OnDragAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            try { DragMove(); } catch { }
        }
    }

    private void OnLangClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string lang })
        {
            _onLanguageChanged(lang);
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
        bool isLocal = provider is "ollama" or "lmstudio";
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
        LocalProbeStatus.Text = UiStrings.T("Wizard.Scanning");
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
                LocalProbeStatus.Text = UiStrings.T("Wizard.NoLocalFound");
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
                LocalProbeStatus.Text = UiStrings.T("Wizard.LocalFound");
            }
            else
            {
                LocalProbeStatus.Text = UiStrings.T("Wizard.NoLocalFound");
            }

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
            LocalProbeStatus.Text = UiStrings.T("Wizard.NoLocalFound");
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
        await RunProbeAsync().ConfigureAwait(true);
    }

    private void OnUseOllamaClick(object sender, RoutedEventArgs e)
    {
        SelectProvider("ollama");
        VerifyStatusText.Text = UiStrings.T("Wizard.LocalSelected");
        VerifyStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0));
    }

    private void OnUseLmStudioClick(object sender, RoutedEventArgs e)
    {
        SelectProvider("lmstudio");
        VerifyStatusText.Text = UiStrings.T("Wizard.LocalSelected");
        VerifyStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0));
    }

    private async void OnVerifyClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        VerifyBtn.IsEnabled = false;
        VerifyStatusText.Text = UiStrings.T("Wizard.Verifying");
        VerifyStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));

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

            bool ok = resp.Ok
                && resp.Result.ValueKind == JsonValueKind.Object
                && resp.Result.TryGetProperty("ok", out var okProp)
                && okProp.ValueKind == JsonValueKind.True;
            string msg = resp.Result.ValueKind == JsonValueKind.Object
                && resp.Result.TryGetProperty("message", out var mp)
                && mp.ValueKind == JsonValueKind.String
                ? mp.GetString() ?? ""
                : "Error";

            VerifyStatusText.Text = msg;
            VerifyStatusText.Foreground = ok
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x5A, 0x7E));
        }
        catch (Exception ex)
        {
            VerifyStatusText.Text = ex.Message;
            VerifyStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x5A, 0x7E));
        }
        finally
        {
            VerifyBtn.IsEnabled = true;
            _busy = false;
        }
    }

    private async void OnFinishClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        FinishBtn.IsEnabled = false;

        try
        {
            var prov = SelectedProvider();
            if (!ProviderPresets.TryGetValue(prov, out var preset))
            {
                preset = (BaseUrl: "https://api.deepseek.com", DefaultModel: "deepseek-chat", SecretKey: "DEEPSEEK_API_KEY");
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
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            VerifyStatusText.Text = ex.Message;
            VerifyStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x5A, 0x7E));
            FinishBtn.IsEnabled = true;
            _busy = false;
        }
    }

    private void OnSkipClick(object sender, RoutedEventArgs e)
    {
        Saved = false;
        DialogResult = false;
        Close();
    }
}
