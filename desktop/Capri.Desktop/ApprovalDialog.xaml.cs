using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Localization;

namespace Capri.Desktop;

public partial class ApprovalDialog : Window
{
    private static readonly HashSet<string> SessionApprovalExcludedTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "run_bash",
        "run_shell",
        "kill_process",
        "write_file",
    };

    public bool Approved { get; private set; }
    public bool RememberForSession { get; private set; }

    public ApprovalDialog(ApprovalPromptModel prompt, bool isTrustedMode = false)
        : this(
            prompt.ToolName,
            prompt.Risk,
            CombineSummaryAndReason(prompt.ToolName, prompt.Summary, prompt.Reason),
            prompt.PrettyArgumentsJson,
            isTrustedMode)
    {
    }

    public ApprovalDialog(string toolName, string risk, string reason, string argsJson, bool isTrustedMode = false)
    {
        InitializeComponent();
        var cleanTool = string.IsNullOrWhiteSpace(toolName) ? UiStrings.T("Approval.UnknownTool") : toolName.Trim();
        var cleanRisk = string.IsNullOrWhiteSpace(risk) ? "ask" : risk.Trim().ToLowerInvariant();

        ToolNameText.Text = cleanTool;
        RiskBadgeText.Text = cleanRisk.ToUpperInvariant();
        ApplyRiskBadgeStyle(cleanRisk);

        ReasonText.Text = string.IsNullOrWhiteSpace(reason) ? cleanTool : reason;
        ArgumentsText.Text = FormatReadablePayload(cleanTool, argsJson);

        // Hide "Allow Session" for tools where backend intentionally rejects session-wide blanket approval
        bool canRemember = !SessionApprovalExcludedTools.Contains(cleanTool) && cleanRisk != "destructive";
        AllowSessionBtn.Visibility = canRemember ? Visibility.Visible : Visibility.Collapsed;

        // Explain clearly why a confirmation appeared even while TRUSTED mode is enabled
        TrustedNoteBanner.Visibility = isTrustedMode ? Visibility.Visible : Visibility.Collapsed;

        Loaded += (_, _) => AllowOnceBtn.Focus();
    }

    private void ApplyRiskBadgeStyle(string risk)
    {
        var (bgHex, borderHex, fgHex) = risk switch
        {
            "destructive" or "forbidden" => ("#33FF2A6D", "#77FF2A6D", "#FF759F"),
            "memory" => ("#2B9D4EDD", "#669D4EDD", "#D8B4FE"),
            _ => ("#28F59E0B", "#66F59E0B", "#FBBF24"),
        };
        RiskBadgeBorder.Background = (SolidColorBrush)new BrushConverter().ConvertFromString(bgHex)!;
        RiskBadgeBorder.BorderBrush = (SolidColorBrush)new BrushConverter().ConvertFromString(borderHex)!;
        RiskBadgeText.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(fgHex)!;
    }

    private static string FormatReadablePayload(string toolName, string argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson)) return "{}";
        if (toolName.Equals("run_bash", StringComparison.OrdinalIgnoreCase) ||
            toolName.Equals("run_shell", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var doc = JsonDocument.Parse(argsJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("command", out var cmdEl) &&
                    cmdEl.ValueKind == JsonValueKind.String)
                {
                    var cmd = cmdEl.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        return cmd;
                    }
                }
            }
            catch (JsonException)
            {
                // Fall back to raw pretty JSON
            }
        }
        return argsJson.Trim();
    }

    private static string CombineSummaryAndReason(string toolName, string summary, string reason)
    {
        var s = (summary ?? string.Empty).Trim();
        var r = (reason ?? string.Empty).Trim();
        // Shell tools already display the full command in ArgumentsText; avoid duplicating huge commands in ReasonText.
        if (toolName.Equals("run_bash", StringComparison.OrdinalIgnoreCase) ||
            toolName.Equals("run_shell", StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrEmpty(r) ? r : s;
        }
        if (string.IsNullOrEmpty(s)) return r;
        if (string.IsNullOrEmpty(r) || string.Equals(s, r, StringComparison.OrdinalIgnoreCase)) return s;
        return $"{s}\n{r}";
    }

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { /* ignore */ }
        }
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            OnDenyClick(sender, e);
        }
        else if (e.Key == Key.Enter)
        {
            // Never hijack Enter when a button (Deny, Close, Copy, AllowSession, AllowOnce)
            // or the payload text box has keyboard focus — let the focused control handle it.
            if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.ButtonBase
                || ArgumentsText.IsKeyboardFocused)
            {
                return;
            }
            e.Handled = true;
            OnAllowOnceClick(sender, e);
        }
    }

    private void OnCopyPayloadClick(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(ArgumentsText.Text);
            CopyPayloadBtn.Content = UiStrings.T("Approval.CopiedBtn");
        }
        catch
        {
            // Ignore clipboard contention
        }
    }

    private void OnDenyClick(object sender, RoutedEventArgs e)
    {
        Approved = false;
        RememberForSession = false;
        DialogResult = false;
    }

    private void OnAllowOnceClick(object sender, RoutedEventArgs e)
    {
        Approved = true;
        RememberForSession = false;
        DialogResult = true;
    }

    private void OnAllowSessionClick(object sender, RoutedEventArgs e)
    {
        Approved = true;
        RememberForSession = true;
        DialogResult = true;
    }
}
