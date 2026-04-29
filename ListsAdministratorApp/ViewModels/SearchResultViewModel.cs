namespace ListsAdministratorApp.ViewModels;

public sealed class SearchResultViewModel
{
    public SearchResultViewModel(string name, string fullPath, bool isFolder, string displayPath)
    {
        Name = name;
        FullPath = fullPath;
        IsFolder = isFolder;
        DisplayPath = displayPath;
    }

    public string Name { get; }

    public string FullPath { get; }

    public bool IsFolder { get; }

    public string DisplayPath { get; }

    public string KindLabel => IsFolder ? "Carpeta" : "Archivo";
}
