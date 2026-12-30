using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Localization;

namespace Capri.Desktop;

public partial class ApiKeysWindow : Window
{
    private static readonly string[] AllSlotKeys =
    [
        "GEMINI_API_KEY",
        "GROQ_API_KEY",
        "DEEPSEEK_API_KEY",
        "OPENROUTER_API_KEY",
        "OPENAI_API_KEY",
        "SAMBANOVA_API_KEY",
        "FISH_AUDIO_API_KEY",
        "ELEVENLABS_API_KEY",
        "CAPRI_API_KEY",
    ];

    private readonly BrainIpcClient _brain;
    private readonly Dictionary<string, string> _hints = new(StringComparer.OrdinalIgnoreCase);
    private bool _busy;

    public JsonElement? LastSecretsResult { get; private set; }

    public ApiKeysWindow(BrainIpcClient brain, IReadOnlyDictionary<string, string> initialHints)
    {
        InitializeComponent();
        _brain = brain;
        foreach (var kv in initialHints)
        {
            _hints[kv.Key] = kv.Value;
        }

        TitleText.Text = UiStrings.T("Keys.Title");
        SubtitleText.Text = UiStrings.T("Keys.Subtitle");
        CloseBtn.Content = UiStrings.T("Keys.CloseBtn");
        RebuildList();
    }

    private void RebuildList()
    {
        KeysHostPanel.Children.Clear();

        // Sort configured keys first so the user immediately sees everything saved in .env
        var ordered = AllSlotKeys
            .OrderByDescending(k => _hints.TryGetValue(k, out var h) && !string.IsNullOrWhiteSpace(h))
            .ToList();

        foreach (var envKey in ordered)
        {
            _hints.TryGetValue(envKey, out var hint);
            bool isSet = !string.IsNullOrWhiteSpace(hint);

            var card = new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x12, 0x15, 0x24)),
                BorderBrush = new SolidColorBrush(isSet
                    ? System.Windows.Media.Color.FromArgb(0x55, 0x00, 0xF5, 0xA0)
                    : System.Windows.Media.Color.FromRgb(0x25, 0x2A, 0x40)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(11, 8, 11, 9),
                Margin = new Thickness(0, 0, 0, 7),
            };

            var stack = new StackPanel();

            // Row 1: Provider name + ENV_KEY + status badge + Delete button
            var topDock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };

            if (isSet)
            {
                var delBtn = new System.Windows.Controls.Button
                {
                    Content = UiStrings.T("Keys.DeleteBtn"),
                    Height = 22,
                    Padding = new Thickness(9, 0, 9, 0),
                    FontSize = 10.5,
                    Margin = new Thickness(6, 0, 0, 0),
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x75, 0x9F)),
                    Style = (Style)FindResource("CapriGhostButton"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                DockPanel.SetDock(delBtn, Dock.Right);
                var envKeyCapture = envKey;
                delBtn.Click += async (_, _) => await DeleteKeyAsync(envKeyCapture);
                topDock.Children.Add(delBtn);
            }

            var badge = new Border
            {
                Background = new SolidColorBrush(isSet
                    ? System.Windows.Media.Color.FromRgb(0x06, 0x36, 0x23)
                    : System.Windows.Media.Color.FromRgb(0x1A, 0x1E, 0x30)),
                BorderBrush = new SolidColorBrush(isSet
                    ? System.Windows.Media.Color.FromArgb(0x55, 0x00, 0xF5, 0x9B)
                    : System.Windows.Media.Color.FromRgb(0x33, 0x3B, 0x56)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 1, 7, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = isSet ? $"● SET  {hint}" : UiStrings.T("Keys.NotSet"),
                    FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(isSet
                        ? System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0x9B)
                        : System.Windows.Media.Color.FromRgb(0x7F, 0x88, 0xA3)),
                },
            };
            DockPanel.SetDock(badge, Dock.Right);
            topDock.Children.Add(badge);

            var titleStack = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = UiStrings.T($"Keys.Slot.{envKey}"),
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE6, 0xEA, 0xF2)),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = $"  {envKey}",
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B)),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
            });
            topDock.Children.Add(titleStack);
            stack.Children.Add(topDock);

            // Row 2: PasswordBox (replace/set) + Save button
            var editGrid = new Grid();
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var pwdBox = new PasswordBox
            {
                Height = 28,
                MinHeight = 28,
                Padding = new Thickness(8, 3, 8, 3),
                Style = (Style)FindResource("CapriDarkPasswordBox"),
            };
            Grid.SetColumn(pwdBox, 0);

            var saveBtn = new System.Windows.Controls.Button
            {
                Content = UiStrings.T("Keys.SaveBtn"),
                Height = 28,
                Padding = new Thickness(11, 0, 11, 0),
                Margin = new Thickness(7, 0, 0, 0),
                FontSize = 11,
                Style = (Style)FindResource("CapriGhostButton"),
            };
            Grid.SetColumn(saveBtn, 1);

            var keyCapture = envKey;
            saveBtn.Click += async (_, _) => await SaveKeyAsync(keyCapture, pwdBox);
            pwdBox.KeyDown += async (_, ke) =>
            {
                if (ke.Key == Key.Enter)
                {
                    ke.Handled = true;
                    await SaveKeyAsync(keyCapture, pwdBox);
                }
            };

            editGrid.Children.Add(pwdBox);
            editGrid.Children.Add(saveBtn);
            stack.Children.Add(editGrid);

            card.Child = stack;
            KeysHostPanel.Children.Add(card);
        }
    }

    private async Task SaveKeyAsync(string envKey, PasswordBox pwdBox)
    {
        if (_busy) return;
        var val = pwdBox.Password.Trim();
        if (string.IsNullOrEmpty(val))
        {
            StatusText.Text = UiStrings.T("Keys.EmptyInput");
            return;
        }
        if (!_brain.IsConnected)
        {
            StatusText.Text = UiStrings.T("Hub.StatusBrainOffline");
            return;
        }

        _busy = true;
        KeysHostPanel.IsEnabled = false;
        try
        {
            var resp = await _brain.SetSecretAsync(envKey, val).ConfigureAwait(true);
            pwdBox.Clear();
            LastSecretsResult = resp.Result;
            SyncHintsFromResult(resp.Result);
            RebuildList();
            StatusText.Text = UiStrings.F("Keys.SavedMsg", envKey);
        }
        catch (Exception ex)
        {
            StatusText.Text = UiStrings.F("Settings.KeyClearErr", ex.Message);
        }
        finally
        {
            KeysHostPanel.IsEnabled = true;
            _busy = false;
        }
    }

    private async Task DeleteKeyAsync(string envKey)
    {
        if (_busy) return;
        if (!_brain.IsConnected)
        {
            StatusText.Text = UiStrings.T("Hub.StatusBrainOffline");
            return;
        }

        _busy = true;
        KeysHostPanel.IsEnabled = false;
        try
        {
            var resp = await _brain.SetSecretAsync(envKey, string.Empty).ConfigureAwait(true);
            LastSecretsResult = resp.Result;
            SyncHintsFromResult(resp.Result);
            RebuildList();
            StatusText.Text = UiStrings.F("Keys.DeletedMsg", envKey);
        }
        catch (Exception ex)
        {
            StatusText.Text = UiStrings.F("Settings.KeyClearErr", ex.Message);
        }
        finally
        {
            KeysHostPanel.IsEnabled = true;
            _busy = false;
        }
    }

    private void SyncHintsFromResult(JsonElement result)
    {
        if (result.TryGetProperty("secrets_hints", out var hintsEl) && hintsEl.ValueKind == JsonValueKind.Object)
        {
            _hints.Clear();
            foreach (var prop in hintsEl.EnumerateObject())
            {
                _hints[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }
        }
    }

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }
}
