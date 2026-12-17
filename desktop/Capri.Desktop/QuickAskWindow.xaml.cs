using System.IO;
using System.Windows;
using System.Windows.Input;
using Capri.Desktop.Core.Ipc;

namespace Capri.Desktop;

public partial class QuickAskWindow : Window
{
    public event Func<string, IReadOnlyList<ChatAttachment>, Action<string>, Task>? QuickAskSubmitted;
    public event Action? OpenCyberdeckRequested;
    public event Action? CancelActiveRequested;
    public event Action? SnipRequested;
    public event Func<Task<string?>>? VoiceCaptureRequested;

    private const int MaxAttachments = 6;
    private readonly TempAttachmentTracker _tempTracker;
    private readonly List<ChatAttachment> _attachments = new();
    private bool _busy;

    public QuickAskWindow(TempAttachmentTracker? tempTracker = null)
    {
        _tempTracker = tempTracker ?? new TempAttachmentTracker();
        InitializeComponent();
    }

    public void FocusInput()
    {
        Show();
        Activate();
        QueryBox.Focus();
        QueryBox.SelectAll();
    }

    public void AttachImage(string filePath, bool isTemp = false)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        if (_attachments.Count >= MaxAttachments ||
            _attachments.Any(a => string.Equals(a.Path, filePath, StringComparison.OrdinalIgnoreCase)))
        {
            if (isTemp)
            {
                _tempTracker.DiscardTempFile(filePath);
            }
            return;
        }
        if (isTemp)
        {
            _tempTracker.RegisterTempFile(filePath);
        }
        _attachments.Add(new ChatAttachment(filePath, "image"));
        AttachBadgeText.Text = _attachments.Count == 1
            ? $"[{Path.GetFileName(filePath)}]"
            : $"[{_attachments.Count} attachments]";
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
    }

    private void OnQueryKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SubmitAsync();
        }
    }

    private void OnSendClick(object sender, RoutedEventArgs e) => _ = SubmitAsync();

    private void OnCancelClick(object sender, RoutedEventArgs e) => CancelActiveRequested?.Invoke();

    private void OnSnipClick(object sender, RoutedEventArgs e)
    {
        Hide();
        SnipRequested?.Invoke();
    }

    private async void OnMicClick(object sender, RoutedEventArgs e)
    {
        if (VoiceCaptureRequested is null) return;
        MicButton.IsEnabled = false;
        MicButton.Content = "...";
        try
        {
            var text = await VoiceCaptureRequested.Invoke().ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(text))
            {
                QueryBox.Text = string.IsNullOrWhiteSpace(QueryBox.Text) ? text : $"{QueryBox.Text} {text}";
                QueryBox.CaretIndex = QueryBox.Text.Length;
                QueryBox.Focus();
            }
        }
        finally
        {
            MicButton.Content = "Mic";
            MicButton.IsEnabled = true;
        }
    }

    private void OnOpenDeckClick(object sender, RoutedEventArgs e)
    {
        Hide();
        OpenCyberdeckRequested?.Invoke();
    }

    private void OnHideClick(object sender, RoutedEventArgs e) => Hide();

    private async Task SubmitAsync()
    {
        var text = QueryBox.Text.Trim();
        if (_busy || (string.IsNullOrEmpty(text) && _attachments.Count == 0) || QuickAskSubmitted is null)
        {
            return;
        }

        var prompt = string.IsNullOrEmpty(text) ? "Проанализируй прикреплённые материалы." : text;
        var atts = _attachments.ToArray();
        _attachments.Clear();
        AttachBadgeText.Text = string.Empty;

        _busy = true;
        SendButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        ReplyPreviewText.Text = "Thinking...";
        try
        {
            await QuickAskSubmitted.Invoke(prompt, atts, preview =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    ReplyPreviewText.Text = preview;
                });
            });
        }
        catch (Exception ex)
        {
            ReplyPreviewText.Text = $"Error: {ex.Message}";
        }
        finally
        {
            _busy = false;
            SendButton.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed;
        }
    }
}
