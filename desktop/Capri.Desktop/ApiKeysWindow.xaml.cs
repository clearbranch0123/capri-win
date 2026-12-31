using System.Diagnostics;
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
    private sealed record KeySlotMeta(string EnvKey, string? GetKeyUrl);

    private static readonly KeySlotMeta[] AllSlots =
    [
        new("GEMINI_API_KEY", "https://aistudio.google.com/apikey"),
        new("GROQ_API_KEY", "https://console.groq.com/keys"),
        new("DEEPSEEK_API_KEY", "https://platform.deepseek.com/api_keys"),
        new("OPENROUTER_API_KEY", "https://openrouter.ai/keys"),
        new("OPENAI_API_KEY", "https://platform.openai.com/api-keys"),
        new("SAMBANOVA_API_KEY", "https://cloud.sambanova.ai/apis"),
        new("FISH_AUDIO_API_KEY", "https://fish.audio/app/api-keys/"),
        new("ELEVENLABS_API_KEY", "https://elevenlabs.io/app/settings/api-keys"),
        new("CAPRI_API_KEY", null),
    ];

    private readonly BrainIpcClient _brain;
    private readonly Dictionary<string, string> _hints = new(StringComparer.OrdinalIgnoreCase);
    private string? _editingEnvKey;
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

        var activeSlots = AllSlots
            .Where(s => _hints.TryGetValue(s.EnvKey, out var h) && !string.IsNullOrWhiteSpace(h))
            .ToList();
        var availableSlots = AllSlots
            .Where(s => !(_hints.TryGetValue(s.EnvKey, out var h) && !string.IsNullOrWhiteSpace(h)))
            .ToList();

        if (activeSlots.Count > 0)
        {
            KeysHostPanel.Children.Add(BuildSectionHeader(
                UiStrings.T("Keys.SectionActive"),
                System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                isFirst: true));
            foreach (var slot in activeSlots)
            {
                KeysHostPanel.Children.Add(BuildKeyCard(slot, isSet: true));
            }
        }

        if (availableSlots.Count > 0)
        {
            KeysHostPanel.Children.Add(BuildSectionHeader(
                UiStrings.T("Keys.SectionAvailable"),
                System.Windows.Media.Color.FromRgb(0x7F, 0x88, 0xA3),
                isFirst: activeSlots.Count == 0));
            foreach (var slot in availableSlots)
            {
                KeysHostPanel.Children.Add(BuildKeyCard(slot, isSet: false));
            }
        }
    }

    private static UIElement BuildSectionHeader(string title, System.Windows.Media.Color accent, bool isFirst)
    {
        var sp = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Margin = new Thickness(2, isFirst ? 0 : 12, 0, 6),
        };
        sp.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
        });
        sp.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
        });
        return sp;
    }

    private UIElement BuildKeyCard(KeySlotMeta slot, bool isSet)
    {
        _hints.TryGetValue(slot.EnvKey, out var hint);
        bool isEditing = string.Equals(_editingEnvKey, slot.EnvKey, StringComparison.OrdinalIgnoreCase);

        var card = new Border
        {
            Background = new SolidColorBrush(isEditing
                ? System.Windows.Media.Color.FromRgb(0x16, 0x1B, 0x2E)
                : isSet
                    ? System.Windows.Media.Color.FromRgb(0x11, 0x18, 0x24)
                    : System.Windows.Media.Color.FromRgb(0x0F, 0x12, 0x1E)),
            BorderBrush = new SolidColorBrush(isEditing
                ? System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8)
                : isSet
                    ? System.Windows.Media.Color.FromArgb(0x55, 0x00, 0xF5, 0xA0)
                    : System.Windows.Media.Color.FromRgb(0x22, 0x28, 0x3D)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 6),
        };

        var stack = new StackPanel();
        var topDock = new DockPanel();

        // Right-side compact actions (clear visual hierarchy!)
        var actions = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(actions, Dock.Right);

        if (isSet)
        {
            actions.Children.Add(new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x06, 0x36, 0x23)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, 0x00, 0xF5, 0x9B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = $"● {hint}",
                    FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0x9B)),
                },
            });

            if (!isEditing)
            {
                var editBtn = new System.Windows.Controls.Button
                {
                    Content = UiStrings.T("Keys.EditBtn"),
                    Height = 24,
                    Padding = new Thickness(9, 0, 9, 0),
                    FontSize = 10.5,
                    Margin = new Thickness(0, 0, 5, 0),
                    Style = (Style)FindResource("CapriGhostButton"),
                };
                var kCap = slot.EnvKey;
                editBtn.Click += (_, _) =>
                {
                    _editingEnvKey = kCap;
                    RebuildList();
                };
                actions.Children.Add(editBtn);
            }

            var delBtn = new System.Windows.Controls.Button
            {
                Content = UiStrings.T("Keys.DeleteBtn"),
                Height = 24,
                Padding = new Thickness(9, 0, 9, 0),
                FontSize = 10.5,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x75, 0x9F)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x66, 0xD8, 0x0F, 0x4C)),
                Style = (Style)FindResource("CapriGhostButton"),
            };
            var delCap = slot.EnvKey;
            delBtn.Click += async (_, _) => await DeleteKeyAsync(delCap);
            actions.Children.Add(delBtn);
        }
        else
        {
            if (!string.IsNullOrEmpty(slot.GetKeyUrl))
            {
                var linkBtn = BuildGetKeyLinkButton(slot.GetKeyUrl);
                linkBtn.Margin = new Thickness(0, 0, 6, 0);
                actions.Children.Add(linkBtn);
            }

            if (!isEditing)
            {
                var addBtn = new System.Windows.Controls.Button
                {
                    Content = UiStrings.T("Keys.AddBtn"),
                    Height = 24,
                    Padding = new Thickness(10, 0, 10, 0),
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8)),
                    BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x66, 0x38, 0xBD, 0xF8)),
                    Style = (Style)FindResource("CapriGhostButton"),
                };
                var kCap = slot.EnvKey;
                addBtn.Click += (_, _) =>
                {
                    _editingEnvKey = kCap;
                    RebuildList();
                };
                actions.Children.Add(addBtn);
            }
        }

        topDock.Children.Add(actions);

        // Left-side title + subtle ENV_KEY subtitle
        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = UiStrings.T($"Keys.Slot.{slot.EnvKey}"),
            Foreground = new SolidColorBrush(isSet
                ? System.Windows.Media.Color.FromRgb(0xF8, 0xFA, 0xFC)
                : System.Windows.Media.Color.FromRgb(0xC8, 0xD0, 0xE0)),
            FontSize = 12.5,
            FontWeight = isSet ? FontWeights.SemiBold : FontWeights.Normal,
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = slot.EnvKey,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x5E, 0x6A, 0x84)),
            FontSize = 9.5,
            Margin = new Thickness(0, 1, 0, 0),
        });
        topDock.Children.Add(titleStack);
        stack.Children.Add(topDock);

        // Inline editor expands ONLY for the selected slot -> zero visual clutter
        if (isEditing)
        {
            var editGrid = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var pwdBox = new PasswordBox
            {
                Height = 30,
                MinHeight = 30,
                Padding = new Thickness(9, 4, 9, 4),
                Style = (Style)FindResource("CapriDarkPasswordBox"),
            };
            Grid.SetColumn(pwdBox, 0);

            var saveBtn = new System.Windows.Controls.Button
            {
                Content = UiStrings.T("Keys.SaveBtn"),
                Height = 30,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(7, 0, 0, 0),
                FontSize = 11,
                Style = (Style)FindResource("CapriPrimaryButton"),
            };
            Grid.SetColumn(saveBtn, 1);

            var cancelBtn = new System.Windows.Controls.Button
            {
                Content = UiStrings.T("Keys.CancelBtn"),
                Height = 30,
                Padding = new Thickness(9, 0, 9, 0),
                Margin = new Thickness(5, 0, 0, 0),
                FontSize = 11,
                Style = (Style)FindResource("CapriGhostButton"),
            };
            Grid.SetColumn(cancelBtn, 2);

            var keyCapture = slot.EnvKey;
            saveBtn.Click += async (_, _) => await SaveKeyAsync(keyCapture, pwdBox);
            cancelBtn.Click += (_, _) =>
            {
                _editingEnvKey = null;
                RebuildList();
            };
            pwdBox.KeyDown += async (_, ke) =>
            {
                if (ke.Key == Key.Enter)
                {
                    ke.Handled = true;
                    await SaveKeyAsync(keyCapture, pwdBox);
                }
                else if (ke.Key == Key.Escape)
                {
                    ke.Handled = true;
                    _editingEnvKey = null;
                    RebuildList();
                }
            };

            editGrid.Children.Add(pwdBox);
            editGrid.Children.Add(saveBtn);
            editGrid.Children.Add(cancelBtn);
            stack.Children.Add(editGrid);

            if (isSet && !string.IsNullOrEmpty(slot.GetKeyUrl))
            {
                var linkRow = new StackPanel
                {
                    Orientation = System.Windows.Controls.Orientation.Horizontal,
                    Margin = new Thickness(0, 6, 0, 0),
                };
                linkRow.Children.Add(BuildGetKeyLinkButton(slot.GetKeyUrl));
                stack.Children.Add(linkRow);
            }

            pwdBox.Loaded += (_, _) => pwdBox.Focus();
        }

        card.Child = stack;
        return card;
    }

    private System.Windows.Controls.Button BuildGetKeyLinkButton(string url)
    {
        var btn = new System.Windows.Controls.Button
        {
            Content = UiStrings.T("Keys.GetKeyBtn"),
            Height = 24,
            Padding = new Thickness(8, 0, 8, 0),
            FontSize = 10.5,
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8)),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = url,
            Style = (Style)FindResource("CapriGhostButton"),
        };
        btn.Click += (_, _) => OpenProviderKeyUrl(url);
        return btn;
    }

    private void OpenProviderKeyUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            StatusText.Text = UiStrings.F("Settings.KeyClearErr", ex.Message);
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
            _editingEnvKey = null;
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
            if (string.Equals(_editingEnvKey, envKey, StringComparison.OrdinalIgnoreCase))
            {
                _editingEnvKey = null;
            }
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
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_editingEnvKey is not null)
            {
                _editingEnvKey = null;
                RebuildList();
                return;
            }
            Close();
        }
    }
}
