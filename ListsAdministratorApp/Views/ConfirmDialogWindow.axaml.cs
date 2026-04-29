using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ListsAdministratorApp.Views;

public partial class ConfirmDialogWindow : Window
{
    private TaskCompletionSource<bool>? _completionSource;

    public ConfirmDialogWindow()
    {
        InitializeComponent();
    }

    public Task<bool> ShowAsync(Window owner, string message)
    {
        TitleBlock.Text = Title ?? "Confirmar";
        MessageBlock.Text = message;
        _completionSource = new TaskCompletionSource<bool>();
        Closed += HandleClosed;
        _ = ShowDialog(owner);
        return _completionSource.Task;
    }

    private void HandleClosed(object? sender, System.EventArgs e)
    {
        Closed -= HandleClosed;
        _completionSource?.TrySetResult(false);
    }

    private void ConfirmClicked(object? sender, RoutedEventArgs e)
    {
        _completionSource?.TrySetResult(true);
        Close();
    }

    private void CancelClicked(object? sender, RoutedEventArgs e)
    {
        _completionSource?.TrySetResult(false);
        Close();
    }
}
