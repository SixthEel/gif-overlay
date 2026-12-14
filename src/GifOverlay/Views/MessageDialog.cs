using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GifOverlay.Views;

/// <summary>
/// Minimal modal message box. Avalonia has no <c>MessageBox</c>, so this stands in for the
/// WinForms <c>MessageBox.Show</c> calls in the original (error dialogs for failed loads and
/// informational dialogs for "nothing selected").
/// </summary>
internal sealed class MessageDialog : Window
{
    private MessageDialog(string title, string message, bool isError)
    {
        Title = title;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        CanMaximize = false;
        CanMinimize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var okButton = new Button
        {
            Content = "OK",
            MinWidth = 88,
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        okButton.Click += (_, _) => Close();

        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
        };

        if (isError)
        {
            text.Foreground = new SolidColorBrush(Color.Parse("#B3261E"));
        }

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 18,
            Children = { text, okButton },
        };
    }

    public static Task ShowAsync(Window owner, string title, string message, bool isError = false) =>
        new MessageDialog(title, message, isError).ShowDialog(owner);
}
