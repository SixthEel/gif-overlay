using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GifOverlay.Views;

internal enum CloseChoice { CloseAllAndExit, Minimize, Cancel }

internal sealed class CloseChoiceDialog : Window
{
    private CloseChoice _choice = CloseChoice.Cancel;

    private CloseChoiceDialog(string message)
    {
        Title = "GIFs are still showing";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        CanMaximize = false;
        CanMinimize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
        };

        var closeAll = new Button { Content = "Close all GIFs and exit", MinWidth = 150 };
        var minimize = new Button { Content = "Minimize to tray", MinWidth = 120 };
        var cancel = new Button { Content = "Cancel", MinWidth = 88, IsCancel = true };

        closeAll.Click += (_, _) => { _choice = CloseChoice.CloseAllAndExit; Close(); };
        minimize.Click += (_, _) => { _choice = CloseChoice.Minimize; Close(); };
        cancel.Click += (_, _) => { _choice = CloseChoice.Cancel; Close(); };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, minimize, closeAll },
        };

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 18,
            Children = { text, buttons },
        };
    }

    public static Task<CloseChoice> ShowAsync(Window owner, string message) =>
        ShowDialogAsync(owner, message);

    private static async Task<CloseChoice> ShowDialogAsync(Window owner, string message)
    {
        var dlg = new CloseChoiceDialog(message);
        await dlg.ShowDialog(owner);
        return dlg._choice;
    }
}
