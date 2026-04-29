using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ListsAdministratorApp.Views;

public partial class InputDialogWindow : Window
{
    private TaskCompletionSource<string?>? _completionSource;

    public InputDialogWindow()
    {
        InitializeComponent();
    }

    public Task<string?> ShowAsync(Window owner, string message, string initialValue)
    {
        TitleBlock.Text = Title ?? "Editar";
        MessageBlock.Text = message;
        InputBox.Text = initialValue;
        _completionSource = new TaskCompletionSource<string?>();
        Opened += HandleOpened;
        Closed += HandleClosed;
        _ = ShowDialog(owner);
        return _completionSource.Task;
    }

    private void HandleOpened(object? sender, System.EventArgs e)
    {
        InputBox.Focus();
        InputBox.CaretIndex = InputBox.Text?.Length ?? 0;
        Opened -= HandleOpened;
    }

    private void HandleClosed(object? sender, System.EventArgs e)
    {
        Closed -= HandleClosed;
        _completionSource?.TrySetResult(null);
    }

    private void OkClicked(object? sender, RoutedEventArgs e)
    {
        _completionSource?.TrySetResult(InputBox.Text?.Trim());
        Close();
    }

    private void CancelClicked(object? sender, RoutedEventArgs e)
    {
        _completionSource?.TrySetResult(null);
        Close();
    }
}
