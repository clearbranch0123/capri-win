using System.Windows;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Localization;

namespace Capri.Desktop;

public partial class ApprovalDialog : Window
{
    public bool Approved { get; private set; }
    public bool RememberForSession { get; private set; }

    public ApprovalDialog(ApprovalPromptModel prompt)
        : this(
            prompt.ToolName,
            prompt.Risk,
            CombineSummaryAndReason(prompt.Summary, prompt.Reason),
            prompt.PrettyArgumentsJson)
    {
    }

    public ApprovalDialog(string toolName, string risk, string reason, string argsJson)
    {
        InitializeComponent();
        ToolNameText.Text = string.IsNullOrWhiteSpace(toolName) ? UiStrings.T("Approval.UnknownTool") : toolName;
        RiskBadgeText.Text = string.IsNullOrWhiteSpace(risk) ? "ASK" : risk.ToUpperInvariant();
        ReasonText.Text = reason;
        ArgumentsText.Text = string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson;
    }

    private static string CombineSummaryAndReason(string summary, string reason)
    {
        var s = summary.Trim();
        var r = reason.Trim();
        if (string.IsNullOrEmpty(s)) return r;
        if (string.IsNullOrEmpty(r) || string.Equals(s, r, StringComparison.OrdinalIgnoreCase)) return s;
        return $"{s}\n{r}";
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
