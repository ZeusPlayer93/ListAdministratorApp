using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ListsAdministratorApp.Views;
//services
namespace ListsAdministratorApp.Services;

public sealed class AvaloniaWorkspaceDialogService : IWorkspaceDialogService
{
    private readonly Window _owner;

    public AvaloniaWorkspaceDialogService(Window owner)
    {
        _owner = owner;
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(string title)
    {
        var files = await GetStorageProvider().OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Documentos e imágenes")
                {
                    Patterns =
                    [
                        "*.txt",
                        "*.md",
                        "*.rtf",
                        "*.doc",
                        "*.docx",
                        "*.pdf",
                        "*.png",
                        "*.jpg",
                        "*.jpeg",
                        "*.gif",
                        "*.bmp",
                        "*.webp",
                        "*.heic",
                    ],
                },
                new FilePickerFileType("Todos los archivos")
                {
                    Patterns = ["*"],
                },
            ],
        });

        return files.Select(file => file.TryGetLocalPath()).Where(path => path is not null).Select(path => path!).ToArray();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await GetStorageProvider().OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });

        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PromptAsync(string title, string message, string? initialValue = null)
    {
        var dialog = new InputDialogWindow
        {
            Title = title,
        };

        return await dialog.ShowAsync(_owner, message, initialValue ?? string.Empty);
    }

    public async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new ConfirmDialogWindow
        {
            Title = title,
        };

        return await dialog.ShowAsync(_owner, message);
    }

    private IStorageProvider GetStorageProvider()
    {
        return TopLevel.GetTopLevel(_owner)?.StorageProvider
               ?? throw new System.InvalidOperationException("No storage provider is available.");
    }
}
