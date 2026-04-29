using CommunityToolkit.Mvvm.ComponentModel;

namespace ListsAdministratorApp.ViewModels;

public sealed class ToastViewModel : ObservableObject
{
    private string _title;
    private string _message;

    public ToastViewModel(string title, string message)
    {
        _title = title;
        _message = message;
    }

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public string Message
    {
        get => _message;
        set => SetProperty(ref _message, value);
    }
}
