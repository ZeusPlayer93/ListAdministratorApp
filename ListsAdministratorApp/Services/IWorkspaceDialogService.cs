using System.Collections.Generic;
using System.Threading.Tasks;

namespace ListsAdministratorApp.Services;

public interface IWorkspaceDialogService
{
    Task<IReadOnlyList<string>> PickFilesAsync(string title);

    Task<string?> PickFolderAsync(string title);

    Task<string?> PromptAsync(string title, string message, string? initialValue = null);

    Task<bool> ConfirmAsync(string title, string message);
}
