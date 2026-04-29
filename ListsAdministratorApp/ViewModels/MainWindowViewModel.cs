using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using ListsAdministratorApp.Services;

namespace ListsAdministratorApp.ViewModels;

public sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    public event EventHandler<object?>? ScrollToItemRequested;

    private readonly IWorkspaceDialogService _dialogs;
    private readonly WorkspaceCatalogStore _catalogStore;
    private readonly ObservableCollection<ToastViewModel> _toasts = new();
    private readonly ObservableCollection<SearchResultViewModel> _searchResults = new();
    private WorkspaceRootViewModel? _selectedRoot;
    private WorkspaceNodeViewModel? _selectedNode;
    private SearchResultViewModel? _selectedSearchResult;
    private string _statusMessage;
    private string _searchQuery = string.Empty;
    private bool _showWelcome = true;
    private bool _isSidebarVisible = true;
    private bool _isSearchSidebarVisible = true;
    private bool _isLightTheme;
    private bool _isSyncing;
    private bool _suppressSearchSelectionClear;
    private WorkspaceSortMode _currentSortMode = WorkspaceSortMode.NameAscending;
    private object? _activeActionItem;
    private Bitmap? _previewImage;
    private string _previewTitle = "Sin vista previa";
    private string _previewSubtitle = "Selecciona un archivo o carpeta para ver información rápida.";
    private string _previewText = string.Empty;

    public MainWindowViewModel(IWorkspaceDialogService dialogs)
    {
        _dialogs = dialogs;
        _catalogStore = new WorkspaceCatalogStore();
        Roots = new ObservableCollection<WorkspaceRootViewModel>();
        Roots.CollectionChanged += (_, _) => RefreshRootState();
        SearchResults = _searchResults;
        SearchResults.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasSearchResults));
            OnPropertyChanged(nameof(SearchResultsCountText));
        };
        _statusMessage = "Cargando carpetas principales...";
        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !string.IsNullOrWhiteSpace(SearchQuery));

        AddRootCommand = new AsyncRelayCommand(AddRootAsync);
        EnterAppCommand = new RelayCommand(EnterApp);
        SelectRootCommand = new RelayCommand<WorkspaceRootViewModel?>(SelectRoot);
        SelectNodeCommand = new RelayCommand<WorkspaceNodeViewModel?>(SelectNode);
        OpenRootCommand = new AsyncRelayCommand<WorkspaceRootViewModel?>(OpenRootAsync);
        RenameRootCommand = new AsyncRelayCommand<WorkspaceRootViewModel?>(RenameRootAsync);
        DeleteRootCommand = new AsyncRelayCommand<WorkspaceRootViewModel?>(DeleteRootAsync);

        OpenSelectedCommand = new AsyncRelayCommand(OpenCurrentSelectionAsync);
        RenameSelectedCommand = new AsyncRelayCommand(RenameCurrentSelectionAsync);
        DeleteSelectedCommand = new AsyncRelayCommand(DeleteCurrentSelectionAsync);
        OpenNodeCommand = new AsyncRelayCommand<WorkspaceNodeViewModel?>(OpenNodeAsync);
        RenameNodeCommand = new AsyncRelayCommand<WorkspaceNodeViewModel?>(RenameNodeAsync);
        DeleteNodeCommand = new AsyncRelayCommand<WorkspaceNodeViewModel?>(DeleteNodeAsync);
        OpenSearchResultCommand = new AsyncRelayCommand<SearchResultViewModel?>(OpenSearchResultAsync);

        AddFilesCommand = new AsyncRelayCommand(AddFilesAsync, CanMutateSelection);
        AddFolderCommand = new AsyncRelayCommand(AddFolderAsync, CanMutateSelection);
        NewFolderCommand = new AsyncRelayCommand(CreateFolderAsync, CanMutateSelection);
        NewTextFileCommand = new AsyncRelayCommand(CreateTextFileAsync, CanMutateSelection);
        RefreshSelectedRootCommand = new RelayCommand(RefreshSelectedRoot);
        ToggleSidebarCommand = new RelayCommand(ToggleSidebar);
        ToggleSearchSidebarCommand = new RelayCommand(ToggleSearchSidebar);

        _ = LoadRootsAsync();
        UpdatePreview();
    }

    private async Task LoadRootsAsync()
    {
        var paths = _catalogStore.Load()
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var roots = await Task.WhenAll(paths.Select(path => Task.Run(() =>
        {
            var model = new WorkspaceRootViewModel(path);
            model.SetSortMode(_currentSortMode, refresh: false);
            model.Refresh();
            return model;
        })));

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            foreach (var root in roots)
            {
                Roots.Add(root);
            }

            var lastSelectedPath = _catalogStore.LoadLastSelectedRootPath();
            if (SelectedRoot is null)
            {
                SelectedRoot = !string.IsNullOrWhiteSpace(lastSelectedPath)
                    ? Roots.FirstOrDefault(root => PathEquals(root.RootPath, lastSelectedPath))
                    : null
                    ?? Roots.FirstOrDefault();
            }

            _statusMessage = Roots.Count == 0
                ? "Añade una carpeta principal con Finder para empezar."
                : "Selecciona una carpeta principal y trabaja sobre sus archivos y subcarpetas.";
            RefreshRootState();
            UpdatePreview();
        });
    }

    public ObservableCollection<WorkspaceRootViewModel> Roots { get; }

    public WorkspaceRootViewModel? SelectedRoot
    {
        get => _selectedRoot;
        set
        {
            var previous = _selectedRoot;
            if (SetProperty(ref _selectedRoot, value))
            {
                HookSelectedRoot(previous, value);
                SelectedNode = null;
                if (!_suppressSearchSelectionClear)
                {
                    SelectedSearchResult = null;
                }
                RefreshSelectionCommands();
                OnPropertyChanged(nameof(SelectedSummary));
                OnPropertyChanged(nameof(HasFilePreview));
                UpdatePreview();
                RefreshSyncState();
                PersistCatalogState();
            }
        }
    }

    public WorkspaceNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (SetProperty(ref _selectedNode, value))
            {
                if (value is not null)
                {
                    value.ExpandAncestors();
                }

                if (!_suppressSearchSelectionClear)
                {
                    SelectedSearchResult = null;
                }
                RefreshSelectionCommands();
                OnPropertyChanged(nameof(SelectedSummary));
                OnPropertyChanged(nameof(HasSelectedNode));
                OnPropertyChanged(nameof(HasFilePreview));
                UpdatePreview();
                RequestScrollToItem(value);
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool ShowWelcome
    {
        get => _showWelcome;
        set => SetProperty(ref _showWelcome, value);
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                SearchCommand.NotifyCanExecuteChanged();
                if (string.IsNullOrWhiteSpace(value))
                {
                    ClearSearchResults();
                }
            }
        }
    }

    public bool IsSidebarVisible
    {
        get => _isSidebarVisible;
        private set
        {
            if (SetProperty(ref _isSidebarVisible, value))
            {
                OnPropertyChanged(nameof(SidebarWidth));
            }
        }
    }

    public bool IsSearchSidebarVisible
    {
        get => _isSearchSidebarVisible;
        private set
        {
            if (SetProperty(ref _isSearchSidebarVisible, value))
            {
                OnPropertyChanged(nameof(SearchSidebarWidth));
            }
        }
    }

    public bool IsLightTheme
    {
        get => _isLightTheme;
        private set
        {
            if (SetProperty(ref _isLightTheme, value))
            {
                OnPropertyChanged(nameof(ThemeToggleLabel));
                OnPropertyChanged(nameof(ThemeToggleIcon));
            }
        }
    }

    public bool IsSyncing
    {
        get => _isSyncing;
        private set => SetProperty(ref _isSyncing, value);
    }

    public AsyncRelayCommand AddRootCommand { get; }

    public RelayCommand EnterAppCommand { get; }

    public RelayCommand<WorkspaceRootViewModel?> SelectRootCommand { get; }

    public RelayCommand<WorkspaceNodeViewModel?> SelectNodeCommand { get; }

    public AsyncRelayCommand<WorkspaceRootViewModel?> OpenRootCommand { get; }

    public AsyncRelayCommand<WorkspaceRootViewModel?> RenameRootCommand { get; }

    public AsyncRelayCommand<WorkspaceRootViewModel?> DeleteRootCommand { get; }

    public AsyncRelayCommand<WorkspaceNodeViewModel?> OpenNodeCommand { get; }

    public AsyncRelayCommand<WorkspaceNodeViewModel?> RenameNodeCommand { get; }

    public AsyncRelayCommand<WorkspaceNodeViewModel?> DeleteNodeCommand { get; }

    public AsyncRelayCommand<SearchResultViewModel?> OpenSearchResultCommand { get; }

    public AsyncRelayCommand OpenSelectedCommand { get; }

    public AsyncRelayCommand RenameSelectedCommand { get; }

    public AsyncRelayCommand DeleteSelectedCommand { get; }

    public AsyncRelayCommand AddFilesCommand { get; }

    public AsyncRelayCommand AddFolderCommand { get; }

    public AsyncRelayCommand NewFolderCommand { get; }

    public AsyncRelayCommand NewTextFileCommand { get; }

    public RelayCommand RefreshSelectedRootCommand { get; }

    public RelayCommand ToggleSidebarCommand { get; }

    public RelayCommand ToggleSearchSidebarCommand { get; }

    public AsyncRelayCommand SearchCommand { get; }

    public ObservableCollection<ToastViewModel> Toasts => _toasts;

    public ObservableCollection<SearchResultViewModel> SearchResults { get; }

    public int TotalItemCount => Roots.Sum(root => root.ItemCount);

    public bool HasRoots => Roots.Count > 0;

    public bool HasNoRoots => !HasRoots;

    public string SelectedSummary => SelectedNode?.Name
        ?? SelectedRoot?.DisplayName
        ?? "Sin selección";

    public bool HasSelectedNode => SelectedNode is not null;

    public bool HasFilePreview => SelectedNode is not null && HasRichPreviewForSelectedNode();

    public SearchResultViewModel? SelectedSearchResult
    {
        get => _selectedSearchResult;
        set
        {
            if (SetProperty(ref _selectedSearchResult, value))
            {
                if (value is not null)
                {
                    _ = NavigateToSearchResultAsync(value);
                }
            }
        }
    }

    public bool HasSearchResults => SearchResults.Count > 0;

    public string SearchResultsCountText => SearchResults.Count == 0
        ? "Sin coincidencias"
        : $"{SearchResults.Count} coincidencia{(SearchResults.Count == 1 ? string.Empty : "es")}";

    public string ThemeToggleLabel => IsLightTheme ? "Tema oscuro" : "Tema claro";

    public string ThemeToggleIcon => IsLightTheme ? "☾" : "☀";

    public string SortLabel => CurrentSortLabel(_currentSortMode);

    public WorkspaceSortMode CurrentSortMode => _currentSortMode;

    public double SidebarWidth => IsSidebarVisible ? 360 : 0;

    public double SearchSidebarWidth => IsSearchSidebarVisible ? 300 : 0;

    public void SetThemeVariant(bool isLight)
    {
        IsLightTheme = isLight;
    }

    public void SetSortMode(WorkspaceSortMode sortMode)
    {
        if (_currentSortMode == sortMode)
        {
            return;
        }

        _currentSortMode = sortMode;
        OnPropertyChanged(nameof(SortLabel));

        foreach (var root in Roots)
        {
            root.SetSortMode(sortMode, refresh: false);
        }

        RefreshSelectedRoot();
        _ = ShowToast("Orden actualizado", $"La vista ahora ordena por {SortLabel.ToLowerInvariant()}.");
    }

    public Bitmap? PreviewImage
    {
        get => _previewImage;
        private set
        {
            if (SetProperty(ref _previewImage, value))
            {
                OnPropertyChanged(nameof(HasPreviewImage));
            }
        }
    }

    public bool HasPreviewImage => PreviewImage is not null;

    public string PreviewTitle
    {
        get => _previewTitle;
        private set => SetProperty(ref _previewTitle, value);
    }

    public string PreviewSubtitle
    {
        get => _previewSubtitle;
        private set => SetProperty(ref _previewSubtitle, value);
    }

    public string PreviewText
    {
        get => _previewText;
        private set => SetProperty(ref _previewText, value);
    }

    private bool HasRichPreviewForSelectedNode()
    {
        if (SelectedNode is null || SelectedNode.IsFolder)
        {
            return false;
        }

        var extension = Path.GetExtension(SelectedNode.FullPath).ToLowerInvariant();
        return IsImageExtension(extension);
    }

    public void SetStatusMessage(string message)
    {
        StatusMessage = message;
    }

    public async Task ShowToast(string title, string message)
    {
        var toast = new ToastViewModel(title, message);
        await Dispatcher.UIThread.InvokeAsync(() => _toasts.Add(toast));

        try
        {
            await Task.Delay(3200);
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => _toasts.Remove(toast));
        }
    }

    private async Task AddRootAsync()
    {
        var folder = await _dialogs.PickFolderAsync("Elegir carpeta principal");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        var normalized = NormalizePath(folder);
        if (Roots.Any(root => PathEquals(root.RootPath, normalized)))
        {
            StatusMessage = "Esa carpeta ya está en la barra lateral.";
            return;
        }

        var root = await Task.Run(() =>
        {
            var model = new WorkspaceRootViewModel(normalized);
            model.SetSortMode(_currentSortMode, refresh: false);
            model.Refresh();
            return model;
        });
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Roots.Add(root);
            PersistCatalogState(root.RootPath);
            SelectedRoot = root;
            SelectedNode = null;
            RefreshRootState();
            root.StartHighlight();
            RequestScrollToItem(root);
            StatusMessage = $"Carpeta principal añadida: {root.DisplayName}.";
            _ = ShowToast("Carpeta añadida", root.DisplayName);
        });
    }

    private void EnterApp()
    {
        ShowWelcome = false;
        StatusMessage = Roots.Count == 0
            ? "Añade una carpeta principal desde Finder para empezar."
            : "Selecciona una carpeta principal y trabaja sobre sus archivos y subcarpetas.";
    }

    private void ToggleSidebar()
    {
        IsSidebarVisible = !IsSidebarVisible;
    }

    private void ToggleSearchSidebar()
    {
        IsSearchSidebarVisible = !IsSearchSidebarVisible;
    }

    private void HookSelectedRoot(WorkspaceRootViewModel? previous, WorkspaceRootViewModel? root)
    {
        if (previous is not null)
        {
            previous.PropertyChanged -= HandleSelectedRootPropertyChanged;
        }

        if (root is not null)
        {
            root.PropertyChanged += HandleSelectedRootPropertyChanged;
            root.SetSortMode(_currentSortMode, refresh: false);
        }
    }

    private void HandleSelectedRootPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceRootViewModel.IsLoadingChildren) or nameof(WorkspaceRootViewModel.ChildrenLoaded))
        {
            RefreshSyncState();
        }
    }

    private void SelectRoot(WorkspaceRootViewModel? root)
    {
        if (root is null)
        {
            return;
        }

        SelectedRoot = root;
        root.StartHighlight();
        root.Refresh();
        StatusMessage = $"Carpeta abierta: {root.DisplayName}.";
    }

    private async Task OpenRootAsync(WorkspaceRootViewModel? root)
    {
        var target = root ?? SelectedRoot;
        if (target is null)
        {
            return;
        }

        if (!Directory.Exists(target.RootPath))
        {
            StatusMessage = $"No se encontró la carpeta principal: {target.DisplayName}.";
            return;
        }

        TryOpenPath(target.RootPath);
        StatusMessage = $"Abriendo carpeta principal: {target.DisplayName}.";
        await Task.CompletedTask;
    }

    private async Task RenameRootAsync(WorkspaceRootViewModel? root)
    {
        var target = root ?? SelectedRoot;
        if (target is null)
        {
            return;
        }

        var currentName = target.DisplayName;
        var newName = await _dialogs.PromptAsync("Renombrar carpeta principal", "Nuevo nombre de la carpeta:", currentName);
        await RenameRootInternalAsync(target, newName);
    }

    private async Task RenameRootInternalAsync(WorkspaceRootViewModel target, string? newName)
    {
        var currentName = target.DisplayName;
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, currentName, StringComparison.Ordinal))
        {
            return;
        }

        var parentDirectory = Directory.GetParent(target.RootPath)?.FullName;
        if (string.IsNullOrWhiteSpace(parentDirectory))
        {
            StatusMessage = "No se pudo renombrar la carpeta principal.";
            return;
        }

        var destination = Path.Combine(parentDirectory, SanitizeName(newName));
        if (Directory.Exists(destination))
        {
            StatusMessage = "Ya existe una carpeta con ese nombre.";
            return;
        }

        Directory.Move(target.RootPath, destination);
        target.RootPath = destination;
        target.EndRename();
        target.StartHighlight();
        PersistCatalogState(destination);
        RefreshRootState();
        UpdatePreview();
        RequestScrollToItem(target);
        StatusMessage = $"Carpeta principal renombrada a {target.DisplayName}.";
        _ = ShowToast("Carpeta renombrada", target.DisplayName);
    }

    private async Task DeleteRootAsync(WorkspaceRootViewModel? root)
    {
        var target = root ?? SelectedRoot;
        if (target is null)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "Eliminar carpeta principal",
            $"Vas a eliminar '{target.DisplayName}' y todo su contenido. Esta acción no se puede deshacer.");

        if (!confirmed)
        {
            return;
        }

        MoveToTrash(target.RootPath);

        var index = Roots.IndexOf(target);
        if (index >= 0)
        {
            Roots.RemoveAt(index);
        }

        target.Dispose();
        PersistCatalogState(SelectedRoot?.RootPath);
        SelectedRoot = Roots.FirstOrDefault();
        RefreshRootState();
        StatusMessage = $"Carpeta principal enviada al basurero: {target.DisplayName}.";
        _ = ShowToast("Enviado al basurero", target.DisplayName);
    }

    private async Task OpenNodeAsync(WorkspaceNodeViewModel? node)
    {
        var target = node ?? SelectedNode;
        if (target is null)
        {
            return;
        }

        if (!target.Exists)
        {
            StatusMessage = $"No se encontró: {target.Name}.";
            return;
        }

        TryOpenPath(target.FullPath);
        StatusMessage = $"Abriendo {target.KindLabel.ToLowerInvariant()}: {target.Name}.";
        _ = ShowToast("Abriendo", target.Name);
        await Task.CompletedTask;
    }

    private async Task RenameNodeInternalAsync(WorkspaceNodeViewModel target, string? newName)
    {
        var currentName = target.Name;
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, currentName, StringComparison.Ordinal))
        {
            target.EndRename();
            return;
        }

        var parentDirectory = target.IsFolder ? Directory.GetParent(target.FullPath)?.FullName : Path.GetDirectoryName(target.FullPath);
        if (string.IsNullOrWhiteSpace(parentDirectory))
        {
            StatusMessage = "No se pudo obtener la carpeta padre.";
            target.EndRename();
            return;
        }

        var destination = Path.Combine(parentDirectory, SanitizeName(newName));
        if (target.IsFolder ? Directory.Exists(destination) : File.Exists(destination))
        {
            StatusMessage = "Ya existe un elemento con ese nombre.";
            target.EndRename();
            return;
        }

        if (target.IsFolder)
        {
            Directory.Move(target.FullPath, destination);
        }
        else
        {
            File.Move(target.FullPath, destination);
        }

        target.EndRename();
        SelectedRoot?.QueueHighlightPaths([destination]);
        RefreshSelectedRoot();
        var selected = SelectedRoot is null
            ? null
            : await SelectedRoot.EnsureNodeVisibleAsync(destination);
        if (selected is not null)
        {
            selected.StartHighlight();
            SelectedNode = selected;
            RequestScrollToItem(selected);
        }
        StatusMessage = $"Elemento renombrado a {Path.GetFileName(destination)}.";
        _ = ShowToast("Elemento renombrado", Path.GetFileName(destination));
    }

    private async Task OpenCurrentSelectionAsync()
    {
        if (SelectedNode is not null)
        {
            await OpenNodeAsync(SelectedNode);
            return;
        }

        await OpenRootAsync(SelectedRoot);
    }

    private async Task RenameNodeAsync(WorkspaceNodeViewModel? node)
    {
        var target = node ?? SelectedNode;
        if (target is null)
        {
            return;
        }

        var newName = await _dialogs.PromptAsync("Renombrar elemento", "Nuevo nombre:", target.Name);
        await RenameNodeInternalAsync(target, newName);
    }

    private void SelectNode(WorkspaceNodeViewModel? node)
    {
        if (node is null)
        {
            return;
        }

        SelectedNode = node;
    }

    private async Task RenameCurrentSelectionAsync()
    {
        if (SelectedNode is not null)
        {
            await RenameNodeAsync(SelectedNode);
            return;
        }

        await RenameRootAsync(SelectedRoot);
    }

    private async Task DeleteNodeAsync(WorkspaceNodeViewModel? node)
    {
        var target = node ?? SelectedNode;
        if (target is null)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "Eliminar elemento",
            $"Vas a eliminar '{target.Name}'. Esta acción no se puede deshacer.");

        if (!confirmed)
        {
            return;
        }

        MoveToTrash(target.FullPath);

        RefreshSelectedRoot();
        SelectedNode = null;
        StatusMessage = $"Enviado al basurero: {target.Name}.";
        _ = ShowToast("Enviado al basurero", target.Name);
    }

    private async Task DeleteCurrentSelectionAsync()
    {
        if (SelectedNode is not null)
        {
            await DeleteNodeAsync(SelectedNode);
            return;
        }

        await DeleteRootAsync(SelectedRoot);
    }

    private async Task AddFilesAsync()
    {
        var targetFolder = GetTargetFolderPath();
        if (targetFolder is null)
        {
            StatusMessage = "Selecciona una carpeta para añadir archivos.";
            return;
        }

        var sources = await _dialogs.PickFilesAsync("Añadir archivos a la carpeta");
        if (sources.Count == 0)
        {
            return;
        }

        var destinationPaths = new List<string>();
        foreach (var source in sources)
        {
            var destination = GetUniqueFilePath(targetFolder, Path.GetFileName(source));
            File.Copy(source, destination);
            destinationPaths.Add(destination);
        }

        SelectedRoot?.QueueHighlightPaths(destinationPaths);
        RefreshSelectedRoot();
        await SelectAndScrollFirstMatchingPathAsync(destinationPaths);
        StatusMessage = $"Se añadieron {sources.Count} archivo(s).";
        _ = ShowToast("Archivos añadidos", $"{sources.Count} archivo(s) incorporados.");
    }

    private async Task AddFolderAsync()
    {
        var targetFolder = GetTargetFolderPath();
        if (targetFolder is null)
        {
            StatusMessage = "Selecciona una carpeta para añadir otra carpeta.";
            return;
        }

        var sourceFolder = await _dialogs.PickFolderAsync("Añadir carpeta a la selección");
        if (string.IsNullOrWhiteSpace(sourceFolder))
        {
            return;
        }

        var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(sourceFolder));
        var destination = GetUniqueDirectoryPath(targetFolder, folderName);
        CopyDirectoryRecursive(sourceFolder, destination);

        SelectedRoot?.QueueHighlightPaths([destination]);
        RefreshSelectedRoot();
        await SelectAndScrollFirstMatchingPathAsync([destination]);
        StatusMessage = $"Carpeta añadida: {folderName}.";
        _ = ShowToast("Carpeta añadida", folderName);
    }

    private async Task CreateFolderAsync()
    {
        var targetFolder = GetTargetFolderPath();
        if (targetFolder is null)
        {
            StatusMessage = "Selecciona una carpeta para crear otra carpeta.";
            return;
        }

        var folderName = await _dialogs.PromptAsync("Nueva carpeta", "Nombre de la nueva carpeta:");
        if (string.IsNullOrWhiteSpace(folderName))
        {
            return;
        }

        var destination = GetUniqueDirectoryPath(targetFolder, folderName);
        Directory.CreateDirectory(destination);

        SelectedRoot?.QueueHighlightPaths([destination]);
        RefreshSelectedRoot();
        await SelectAndScrollFirstMatchingPathAsync([destination]);
        StatusMessage = $"Carpeta creada: {Path.GetFileName(destination)}.";
        _ = ShowToast("Carpeta creada", Path.GetFileName(destination));
    }

    private async Task CreateTextFileAsync()
    {
        var targetFolder = GetTargetFolderPath();
        if (targetFolder is null)
        {
            StatusMessage = "Selecciona una carpeta para crear un archivo.";
            return;
        }

        var fileName = await _dialogs.PromptAsync("Nuevo archivo de texto", "Nombre del archivo:");
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }

        var normalized = EnsureExtension(fileName, ".txt");
        var destination = GetUniqueFilePath(targetFolder, normalized);
        File.WriteAllText(destination, string.Empty);

        SelectedRoot?.QueueHighlightPaths([destination]);
        RefreshSelectedRoot();
        await SelectAndScrollFirstMatchingPathAsync([destination]);
        StatusMessage = $"Archivo creado: {Path.GetFileName(destination)}.";
        _ = ShowToast("Archivo creado", Path.GetFileName(destination));
    }

    public async Task ImportDroppedItemsAsync(object? target, IReadOnlyList<string> droppedPaths)
    {
        var destinationFolder = ResolveDropTargetFolder(target);
        if (destinationFolder is null || droppedPaths.Count == 0)
        {
            return;
        }

        var destinationPaths = new List<string>();
        foreach (var source in droppedPaths)
        {
            if (Directory.Exists(source))
            {
                var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
                var destination = GetUniqueDirectoryPath(destinationFolder, folderName);
                CopyDirectoryRecursive(source, destination);
                destinationPaths.Add(destination);
            }
            else if (File.Exists(source))
            {
                var destination = GetUniqueFilePath(destinationFolder, Path.GetFileName(source));
                File.Copy(source, destination);
                destinationPaths.Add(destination);
            }
        }

        SelectedRoot?.QueueHighlightPaths(destinationPaths);
        RefreshSelectedRoot();
        await SelectAndScrollFirstMatchingPathAsync(destinationPaths);
        StatusMessage = $"Se añadieron {droppedPaths.Count} elemento(s) desde arrastrar y soltar.";
        _ = ShowToast("Importación", $"Se añadieron {droppedPaths.Count} elemento(s).");
    }

    private bool CanMutateSelection()
    {
        return GetTargetFolderPath() is not null;
    }

    private string? GetTargetFolderPath()
    {
        if (SelectedNode?.IsFolder == true)
        {
            return SelectedNode.FullPath;
        }

        if (SelectedNode?.Parent is not null)
        {
            return SelectedNode.Parent.FullPath;
        }

        return SelectedRoot?.RootPath;
    }

    private string? ResolveDropTargetFolder(object? target)
    {
        return target switch
        {
            WorkspaceNodeViewModel node when node.IsFolder => node.FullPath,
            WorkspaceNodeViewModel node when node.Parent is not null => node.Parent.FullPath,
            WorkspaceRootViewModel root => root.RootPath,
            _ => GetTargetFolderPath(),
        };
    }

    private void RefreshSelectedRoot()
    {
        if (SelectedRoot is null)
        {
            return;
        }

        SelectedRoot.Refresh();
        RefreshSyncState();
        RefreshRootState();
        RefreshSelectionCommands();
    }

    private void RefreshSyncState()
    {
        IsSyncing = SelectedRoot?.IsLoadingChildren == true;
    }

    private void PersistCatalogState(string? lastSelectedRootPath = null)
    {
        _catalogStore.Save(Roots.Select(item => item.RootPath), lastSelectedRootPath ?? SelectedRoot?.RootPath);
    }

    private async Task SelectAndScrollFirstMatchingPathAsync(IEnumerable<string> paths)
    {
        if (SelectedRoot is null)
        {
            return;
        }

        var normalizedPaths = paths
            .Select(NormalizePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var path in normalizedPaths)
        {
            var match = await SelectedRoot.EnsureNodeVisibleAsync(path);
            if (match is null)
            {
                continue;
            }

            match.StartHighlight();
            SelectedNode = match;
            RequestScrollToItem(match);
            return;
        }
    }

    private async Task SearchAsync()
    {
        var query = SearchQuery.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            ClearSearchResults();
            return;
        }

        var root = SelectedRoot;
        if (root is null)
        {
            _ = ShowToast("Búsqueda", "Selecciona una carpeta principal para buscar.");
            return;
        }

        IsSyncing = true;
        try
        {
            var matches = await FindSearchResultsAsync(root, query, 25);
            UpdateSearchResults(matches);

            if (matches.Count == 0)
            {
                _ = ShowToast("Sin resultados", $"No encontré '{query}' en {root.DisplayName}.");
                return;
            }

            SelectedSearchResult = null;
            StatusMessage = $"{matches.Count} coincidencia{(matches.Count == 1 ? string.Empty : "es")} encontrada{(matches.Count == 1 ? string.Empty : "s")}.";
            _ = ShowToast("Búsqueda", SearchResultsCountText);
        }
        finally
        {
            RefreshSyncState();
        }
    }

    private async Task<IReadOnlyList<SearchResultViewModel>> FindSearchResultsAsync(WorkspaceRootViewModel root, string query, int limit)
    {
        var results = new List<SearchResultViewModel>(limit);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var comparison = StringComparison.OrdinalIgnoreCase;

        if (root.DisplayName.Contains(query, comparison))
        {
            AddSearchResult(results, seen, root.RootPath, root.DisplayName, isFolder: true, root.DisplayPath, limit);
        }

        CollectLoadedSearchResults(root.Children, query, comparison, results, seen, limit);
        if (results.Count >= limit)
        {
            return results;
        }

        await Task.Run(() =>
        {
            try
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(root.RootPath, "*", SearchOption.AllDirectories))
                {
                    if (results.Count >= limit)
                    {
                        return;
                    }

                    var name = Path.GetFileName(path);
                    if (name.Contains(query, comparison))
                    {
                        AddSearchResult(results, seen, path, name, Directory.Exists(path), path, limit);
                    }
                }
            }
            catch
            {
                return;
            }
        });

        return results;
    }

    private static void CollectLoadedSearchResults(
        IEnumerable<WorkspaceNodeViewModel> nodes,
        string query,
        StringComparison comparison,
        List<SearchResultViewModel> results,
        ISet<string> seen,
        int limit)
    {
        foreach (var node in nodes)
        {
            if (results.Count >= limit)
            {
                return;
            }

            if (node.Name.Contains(query, comparison))
            {
                AddSearchResult(results, seen, node.FullPath, node.Name, node.IsFolder, node.FullPath, limit);
            }

            if (node.IsFolder)
            {
                CollectLoadedSearchResults(node.Children.Where(child => !child.IsLoadingItem), query, comparison, results, seen, limit);
            }
        }
    }

    private static void AddSearchResult(
        List<SearchResultViewModel> results,
        ISet<string> seen,
        string fullPath,
        string name,
        bool isFolder,
        string displayPath,
        int limit)
    {
        var normalized = NormalizePath(fullPath);
        if (results.Count >= limit || !seen.Add(normalized))
        {
            return;
        }

        results.Add(new SearchResultViewModel(name, normalized, isFolder, displayPath));
    }

    private void ClearSearchResults()
    {
        SelectedSearchResult = null;
        SearchResults.Clear();
        OnPropertyChanged(nameof(HasSearchResults));
        OnPropertyChanged(nameof(SearchResultsCountText));
    }

    private void UpdateSearchResults(IEnumerable<SearchResultViewModel> results)
    {
        SearchResults.Clear();
        foreach (var result in results)
        {
            SearchResults.Add(result);
        }
    }

    private async Task NavigateToSearchResultAsync(SearchResultViewModel? result)
    {
        if (result is null || SelectedRoot is null)
        {
            return;
        }

        _suppressSearchSelectionClear = true;
        try
        {
            SelectedSearchResult = result;

            if (PathEquals(result.FullPath, SelectedRoot.RootPath))
            {
                SelectedNode = null;
                RequestScrollToItem(SelectedRoot);
                return;
            }

            var visible = await SelectedRoot.EnsureNodeVisibleAsync(result.FullPath);
            if (visible is null)
            {
                return;
            }

            if (visible.IsFolder)
            {
                visible.IsExpanded = true;
            }

            SelectedNode = visible;
            RequestScrollToItem(visible);
        }
        finally
        {
            _suppressSearchSelectionClear = false;
        }
    }

    private async Task OpenSearchResultAsync(SearchResultViewModel? result)
    {
        if (result is null || SelectedRoot is null)
        {
            return;
        }

        await NavigateToSearchResultAsync(result);

        if (!File.Exists(result.FullPath) && !Directory.Exists(result.FullPath))
        {
            StatusMessage = $"No se encontró: {result.Name}.";
            return;
        }

        TryOpenPath(result.FullPath);
        StatusMessage = $"Abriendo {(result.IsFolder ? "carpeta" : "archivo")}: {result.Name}.";
        _ = ShowToast("Abriendo", result.Name);
    }

    private static string CurrentSortLabel(WorkspaceSortMode sortMode)
    {
        return sortMode switch
        {
            WorkspaceSortMode.NameDescending => "nombre descendente",
            WorkspaceSortMode.TypeAscending => "tipo",
            WorkspaceSortMode.ModifiedDescending => "más recientes",
            _ => "nombre ascendente",
        };
    }

    private WorkspaceNodeViewModel? FindNodeByPath(string path)
    {
        return SelectedRoot is null
            ? null
            : FindNodeByPath(SelectedRoot.Children, NormalizePath(path));
    }

    private static WorkspaceNodeViewModel? FindNodeByPath(IEnumerable<WorkspaceNodeViewModel> nodes, string normalizedPath)
    {
        foreach (var node in nodes)
        {
            if (PathEquals(node.FullPath, normalizedPath))
            {
                return node;
            }

            var match = FindNodeByPath(node.Children, normalizedPath);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static WorkspaceNodeViewModel? FindFirstNodeByPaths(IEnumerable<WorkspaceNodeViewModel> nodes, ISet<string> normalizedPaths)
    {
        foreach (var node in nodes)
        {
            if (normalizedPaths.Contains(NormalizePath(node.FullPath)))
            {
                return node;
            }

            var match = FindFirstNodeByPaths(node.Children, normalizedPaths);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private void RequestScrollToItem(object? item)
    {
        ScrollToItemRequested?.Invoke(this, item);
    }

    private void RefreshSelectionCommands()
    {
        AddFilesCommand.NotifyCanExecuteChanged();
        AddFolderCommand.NotifyCanExecuteChanged();
        NewFolderCommand.NotifyCanExecuteChanged();
        NewTextFileCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(SelectedSummary));
    }

    private void RefreshRootState()
    {
        OnPropertyChanged(nameof(TotalItemCount));
        OnPropertyChanged(nameof(HasRoots));
        OnPropertyChanged(nameof(HasNoRoots));
        OnPropertyChanged(nameof(SelectedSummary));
        OnPropertyChanged(nameof(IsSyncing));
        OnPropertyChanged(nameof(SortLabel));
    }

    public void SetHoverState(object? item, bool visible)
    {
        if (item is null)
        {
            return;
        }

        switch (item)
        {
            case WorkspaceRootViewModel root:
                SetExclusiveActionItem(root, visible);
                break;
            case WorkspaceNodeViewModel node:
                SetExclusiveActionItem(node, visible);
                break;
        }
    }

    public void ClearActionVisibility()
    {
        if (_activeActionItem is null)
        {
            return;
        }

        SetActionsVisible(_activeActionItem, false);
        _activeActionItem = null;
    }

    private void SetExclusiveActionItem(object item, bool visible)
    {
        if (visible)
        {
            if (!ReferenceEquals(_activeActionItem, item) && _activeActionItem is not null)
            {
                SetActionsVisible(_activeActionItem, false);
            }

            _activeActionItem = item;
            SetActionsVisible(item, true);
            return;
        }

        if (ReferenceEquals(_activeActionItem, item))
        {
            SetActionsVisible(item, false);
            _activeActionItem = null;
        }
    }

    private static void SetActionsVisible(object item, bool visible)
    {
        switch (item)
        {
            case WorkspaceRootViewModel root:
                root.SetActionsVisible(visible);
                break;
            case WorkspaceNodeViewModel node:
                node.SetActionsVisible(visible);
                break;
        }
    }

    public void BeginInlineRename(object? item)
    {
        switch (item)
        {
            case WorkspaceRootViewModel root:
                SelectedRoot = root;
                SelectedNode = null;
                root.BeginRename();
                break;
            case WorkspaceNodeViewModel node:
                SelectedNode = node;
                node.BeginRename();
                break;
        }
    }

    public async Task CommitInlineRenameAsync(object? item)
    {
        switch (item)
        {
            case WorkspaceRootViewModel root:
                await RenameRootInternalAsync(root, root.EditText);
                break;
            case WorkspaceNodeViewModel node:
                await RenameNodeInternalAsync(node, node.EditText);
                break;
        }
    }

    public void CancelInlineRename(object? item)
    {
        switch (item)
        {
            case WorkspaceRootViewModel root:
                root.EndRename();
                break;
            case WorkspaceNodeViewModel node:
                node.EndRename();
                break;
        }
    }

    private void UpdatePreview()
    {
        PreviewImage?.Dispose();
        PreviewImage = null;

        if (SelectedNode is not null)
        {
            PreviewTitle = SelectedNode.Name;
            PreviewSubtitle = SelectedNode.FullPath;
            UpdateNodePreview(SelectedNode);
            return;
        }

        if (SelectedRoot is not null)
        {
            PreviewTitle = SelectedRoot.DisplayName;
            PreviewSubtitle = SelectedRoot.DisplayPath;
            PreviewText = SelectedRoot.Exists
                ? $"{SelectedRoot.ItemCount} elementos dentro de esta carpeta principal."
                : "La carpeta principal no existe en disco.";
            return;
        }

        PreviewTitle = "Sin vista previa";
        PreviewSubtitle = "Selecciona un archivo o carpeta para ver información rápida.";
        PreviewText = string.Empty;
    }

    private void UpdateNodePreview(WorkspaceNodeViewModel node)
    {
        if (node.IsFolder)
        {
            PreviewText = string.Empty;
            return;
        }

        var extension = Path.GetExtension(node.FullPath).ToLowerInvariant();
        if (IsImageExtension(extension))
        {
            try
            {
                PreviewImage = new Bitmap(node.FullPath);
                PreviewText = string.Empty;
                return;
            }
            catch
            {
                PreviewText = string.Empty;
                return;
            }
        }

        PreviewText = string.Empty;
    }

    private static bool IsImageExtension(string extension)
    {
        return extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".heic";
    }

    private static void TryOpenPath(string path)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true,
        });
    }

    private static string NormalizePath(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool PathEquals(string first, string second)
    {
        return string.Equals(NormalizePath(first), NormalizePath(second), StringComparison.OrdinalIgnoreCase);
    }

    private static string SanitizeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(name.Trim().Where(ch => !invalid.Contains(ch)).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? name.Trim() : sanitized;
    }

    private static string EnsureExtension(string fileName, string extension)
    {
        return Path.HasExtension(fileName) ? fileName : $"{fileName}{extension}";
    }

    private static string GetUniqueFilePath(string folder, string fileName)
    {
        var destination = Path.Combine(folder, fileName);
        if (!File.Exists(destination))
        {
            return destination;
        }

        var name = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var index = 2;

        while (File.Exists(destination))
        {
            destination = Path.Combine(folder, $"{name} ({index++}){extension}");
        }

        return destination;
    }

    private static string GetUniqueDirectoryPath(string folder, string folderName)
    {
        var destination = Path.Combine(folder, folderName);
        if (!Directory.Exists(destination))
        {
            return destination;
        }

        var index = 2;
        while (Directory.Exists(destination))
        {
            destination = Path.Combine(folder, $"{folderName} ({index++})");
        }

        return destination;
    }

    private static string MoveToTrash(string sourcePath)
    {
        if (OperatingSystem.IsMacOS())
        {
            if (TryMoveToTrashViaAppleScript(sourcePath))
            {
                return sourcePath;
            }
        }

        var trashDirectory = GetTrashDirectory();
        Directory.CreateDirectory(trashDirectory);

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(sourcePath));
        var destination = Path.Combine(trashDirectory, name);
        destination = GetUniqueTrashPath(destination);

        if (Directory.Exists(sourcePath))
        {
            Directory.Move(sourcePath, destination);
            return destination;
        }

        if (File.Exists(sourcePath))
        {
            File.Move(sourcePath, destination);
            return destination;
        }

        throw new FileNotFoundException("The item to move to trash was not found.", sourcePath);
    }

    private static bool TryMoveToTrashViaAppleScript(string sourcePath)
    {
        try
        {
            var escapedPath = sourcePath.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var script = $"tell application \"Finder\" to delete POSIX file \"{escapedPath}\"";

            var process = Process.Start(new ProcessStartInfo
            {
                FileName = "osascript",
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                ArgumentList =
                {
                    "-e",
                    script,
                },
            });

            if (process is null)
            {
                return false;
            }

            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string GetTrashDirectory()
    {
        return OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), ".Trash")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Trash");
    }

    private static string GetUniqueTrashPath(string destination)
    {
        if (!File.Exists(destination) && !Directory.Exists(destination))
        {
            return destination;
        }

        var directory = Path.GetDirectoryName(destination) ?? GetTrashDirectory();
        var fileName = Path.GetFileNameWithoutExtension(destination);
        var extension = Path.GetExtension(destination);
        var index = 2;

        var candidate = destination;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{fileName} ({index++}){extension}");
        }

        return candidate;
    }

    private static void CopyDirectoryRecursive(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var file in Directory.EnumerateFiles(source))
        {
            var destinationFile = Path.Combine(destination, Path.GetFileName(file));
            if (File.Exists(destinationFile))
            {
                destinationFile = GetUniqueFilePath(destination, Path.GetFileName(file));
            }

            File.Copy(file, destinationFile);
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            var destinationDirectory = Path.Combine(destination, Path.GetFileName(directory));
            if (Directory.Exists(destinationDirectory))
            {
                destinationDirectory = GetUniqueDirectoryPath(destination, Path.GetFileName(directory));
            }

            CopyDirectoryRecursive(directory, destinationDirectory);
        }
    }

    public void Dispose()
    {
        if (_selectedRoot is not null)
        {
            _selectedRoot.PropertyChanged -= HandleSelectedRootPropertyChanged;
        }

        _activeActionItem = null;

        foreach (var root in Roots)
        {
            root.Dispose();
        }
    }
}
