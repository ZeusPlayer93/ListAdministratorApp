using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Threading;
using Avalonia.Media;

namespace ListsAdministratorApp.ViewModels;

public sealed class WorkspaceRootViewModel : ObservableObject, IDisposable
{
    private string _rootPath;
    private ObservableCollection<WorkspaceNodeViewModel> _children = new();
    private int _itemCount;
    private bool _exists;
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _refreshDebounceCts;
    private CancellationTokenSource? _loadChildrenCts;
    private bool _loadingChildren;
    private bool _childrenLoaded;
    private Task? _loadChildrenTask;
    private readonly HashSet<string> _pendingHighlightPaths = new(StringComparer.OrdinalIgnoreCase);
    private bool _showActions;
    private bool _isRenaming;
    private string _editText = string.Empty;
    private IBrush? _highlightBrush;
    private WorkspaceSortMode _sortMode = WorkspaceSortMode.NameAscending;

    public WorkspaceRootViewModel(string rootPath)
    {
        _rootPath = rootPath;
        EditText = DisplayName;
    }

    public string RootPath
    {
        get => _rootPath;
        set
        {
            if (SetProperty(ref _rootPath, value))
            {
                OnPropertyChanged(nameof(DisplayName));
                OnPropertyChanged(nameof(DisplayPath));
                Refresh();
            }
        }
    }

    public string DisplayName
    {
        get
        {
            var trimmed = Path.TrimEndingDirectorySeparator(RootPath);
            var name = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(name) ? trimmed : name;
        }
    }

    public string DisplayPath => RootPath;

    public ObservableCollection<WorkspaceNodeViewModel> Children
    {
        get => _children;
        private set => SetProperty(ref _children, value);
    }

    public int ItemCount
    {
        get => _itemCount;
        private set => SetProperty(ref _itemCount, value);
    }

    public bool Exists
    {
        get => _exists;
        private set => SetProperty(ref _exists, value);
    }

    public bool ChildrenLoaded => _childrenLoaded;

    public bool IsLoadingChildren => _loadingChildren;

    public WorkspaceSortMode SortMode
    {
        get => _sortMode;
        set
        {
            if (SetProperty(ref _sortMode, value))
            {
                Refresh();
            }
        }
    }

    public bool ShowActions
    {
        get => _showActions;
        set => SetProperty(ref _showActions, value);
    }

    public bool IsRenaming
    {
        get => _isRenaming;
        set => SetProperty(ref _isRenaming, value);
    }

    public string EditText
    {
        get => _editText;
        set => SetProperty(ref _editText, value);
    }

    public IBrush? HighlightBrush
    {
        get => _highlightBrush;
        private set => SetProperty(ref _highlightBrush, value);
    }

    public void Refresh()
    {
        Exists = Directory.Exists(RootPath);
        RecreateWatcher();

        if (!Exists)
        {
            Children = new ObservableCollection<WorkspaceNodeViewModel>();
            ItemCount = 0;
            _childrenLoaded = false;
            _loadChildrenTask = null;
            OnPropertyChanged(nameof(IsLoadingChildren));
            return;
        }

        _loadChildrenTask = LoadChildrenAsync();
    }

    public void Dispose()
    {
        _refreshDebounceCts?.Cancel();
        _refreshDebounceCts?.Dispose();
        _refreshDebounceCts = null;

        _loadChildrenCts?.Cancel();
        _loadChildrenCts?.Dispose();
        _loadChildrenCts = null;

        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public Task EnsureChildrenLoadedAsync()
    {
        return _loadChildrenTask ?? Task.CompletedTask;
    }

    public void QueueHighlightPaths(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            _pendingHighlightPaths.Add(NormalizePath(path));
        }
    }

    public async Task<WorkspaceNodeViewModel?> EnsureNodeVisibleAsync(string path)
    {
        if (!Exists)
        {
            return null;
        }

        await EnsureChildrenLoadedAsync().ConfigureAwait(false);

        var normalizedTarget = NormalizePath(path);
        var relativePath = Path.GetRelativePath(RootPath, normalizedTarget);
        if (relativePath.StartsWith("..", StringComparison.Ordinal))
        {
            return null;
        }

        WorkspaceNodeViewModel? current = null;
        IEnumerable<WorkspaceNodeViewModel> currentNodes = Children;
        var accumulatedPath = RootPath;

        foreach (var segment in SplitPathSegments(relativePath))
        {
            accumulatedPath = Path.Combine(accumulatedPath, segment);
            current = currentNodes.FirstOrDefault(node => PathEquals(node.FullPath, accumulatedPath));
            if (current is null)
            {
                return null;
            }

            if (current.IsFolder)
            {
                await current.EnsureChildrenLoadedAsync().ConfigureAwait(false);
                currentNodes = current.Children.Where(node => !node.IsLoadingItem).ToArray();
            }
        }

        return current;
    }

    private void RecreateWatcher()
    {
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }

        if (!Exists)
        {
            return;
        }

        _watcher = new FileSystemWatcher(RootPath)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName
                           | NotifyFilters.DirectoryName
                           | NotifyFilters.LastWrite
                           | NotifyFilters.CreationTime
                           | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };

        _watcher.Created += HandleFileSystemEvent;
        _watcher.Changed += HandleFileSystemEvent;
        _watcher.Deleted += HandleFileSystemEvent;
        _watcher.Renamed += HandleFileSystemEvent;
        _watcher.Error += HandleWatcherError;
    }

    private void HandleFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        ScheduleRefresh();
    }

    private void HandleFileSystemEvent(object sender, RenamedEventArgs e)
    {
        ScheduleRefresh();
    }

    private void HandleWatcherError(object sender, ErrorEventArgs e)
    {
        ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        var previous = Interlocked.Exchange(ref _refreshDebounceCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        var token = _refreshDebounceCts!.Token;
        _ = DebouncedRefreshAsync(token);
    }

    private async Task DebouncedRefreshAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(250, token).ConfigureAwait(false);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested)
        {
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() => RefreshFromWatcher());
    }

    private void RefreshFromWatcher()
    {
        Refresh();
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(DisplayPath));
    }

    private async Task LoadChildrenAsync()
    {
        if (_loadingChildren || !Exists)
        {
            return;
        }

        _loadingChildren = true;
        OnPropertyChanged(nameof(IsLoadingChildren));
        _loadChildrenCts?.Cancel();
        _loadChildrenCts?.Dispose();
        _loadChildrenCts = new CancellationTokenSource();

        var token = _loadChildrenCts.Token;

        try
        {
            var nextChildren = new List<WorkspaceNodeViewModel>(256);
            await PopulateAsync(SortEntries(Directory.EnumerateDirectories(RootPath), Directory.EnumerateFiles(RootPath)), nextChildren, token).ConfigureAwait(false);

            if (token.IsCancellationRequested)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Children = new ObservableCollection<WorkspaceNodeViewModel>(nextChildren);
                ItemCount = nextChildren.Count;
                ApplyQueuedHighlights(nextChildren);
                OnPropertyChanged(nameof(IsLoadingChildren));
            });
        }
        finally
        {
            _loadingChildren = false;
            OnPropertyChanged(nameof(IsLoadingChildren));
            _childrenLoaded = true;
            _loadChildrenCts?.Dispose();
            _loadChildrenCts = null;
        }
    }

    private IEnumerable<string> SortEntries(IEnumerable<string> directories, IEnumerable<string> files)
    {
        return _sortMode switch
        {
            WorkspaceSortMode.NameDescending => directories.OrderByDescending(GetDisplayName).Concat(files.OrderByDescending(GetDisplayName)),
            WorkspaceSortMode.TypeAscending => directories.OrderBy(GetDisplayName).Concat(files.OrderBy(GetDisplayName)),
            WorkspaceSortMode.ModifiedDescending => directories.OrderByDescending(path => Directory.GetLastWriteTimeUtc(path)).Concat(files.OrderByDescending(path => File.GetLastWriteTimeUtc(path))),
            _ => directories.OrderBy(GetDisplayName).Concat(files.OrderBy(GetDisplayName)),
        };
    }

    private static IEnumerable<string> SplitPathSegments(string path)
    {
        return path.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool PathEquals(string left, string right)
    {
        return string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static string GetDisplayName(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }

    private async Task PopulateAsync(IEnumerable<string> entries,
        List<WorkspaceNodeViewModel> nextChildren,
        CancellationToken token)
    {
        foreach (var path in entries)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            var node = WorkspaceNodeViewModel.Create(path, null, _sortMode);
            nextChildren.Add(node);

            if (nextChildren.Count % 128 == 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    Children = new ObservableCollection<WorkspaceNodeViewModel>(nextChildren);
                    ItemCount = nextChildren.Count;
                });
                await Task.Yield();
            }
        }
    }

    public void BeginRename()
    {
        EditText = DisplayName;
        IsRenaming = true;
    }

    public void EndRename()
    {
        IsRenaming = false;
        EditText = DisplayName;
    }

    public void StartHighlight()
    {
        HighlightBrush = CreateHighlightBrush(0);
        _ = AnimateHighlightAsync();
    }

    public void SetSortMode(WorkspaceSortMode sortMode, bool refresh = true)
    {
        _sortMode = sortMode;
        if (refresh)
        {
            Refresh();
        }
    }

    public void SetActionsVisible(bool visible)
    {
        ShowActions = visible;
    }

    private async Task AnimateHighlightAsync()
    {
        var duration = TimeSpan.FromSeconds(1.25);
        var steps = 24;
        for (var i = 0; i <= steps; i++)
        {
            var progress = i / (double)steps;
            await Dispatcher.UIThread.InvokeAsync(() => HighlightBrush = CreateHighlightBrush(progress));
            await Task.Delay(TimeSpan.FromMilliseconds(duration.TotalMilliseconds / steps));
        }

        await Dispatcher.UIThread.InvokeAsync(() => HighlightBrush = null);
    }

    private static IBrush CreateHighlightBrush(double progress)
    {
        var shifted = progress;
        var first = ColorFromHsl(210 + shifted * 50, 0.96, 0.55);
        var second = ColorFromHsl(188 + shifted * 70, 0.94, 0.50);
        var third = ColorFromHsl(232 + shifted * 35, 0.88, 0.46);

        var brush = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative),
        };
        brush.GradientStops.Add(new GradientStop(first, 0));
        brush.GradientStops.Add(new GradientStop(second, 0.5));
        brush.GradientStops.Add(new GradientStop(third, 1));
        return brush;
    }

    private static Color ColorFromHsl(double hue, double saturation, double lightness)
    {
        hue %= 360;
        var c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var x = c * (1 - Math.Abs((hue / 60) % 2 - 1));
        var m = lightness - c / 2;

        var (r1, g1, b1) = hue switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };

        return Color.FromArgb(
            255,
            (byte)Math.Round((r1 + m) * 255),
            (byte)Math.Round((g1 + m) * 255),
            (byte)Math.Round((b1 + m) * 255));
    }

    private void ApplyQueuedHighlights(IEnumerable<WorkspaceNodeViewModel> nodes)
    {
        HighlightQueuedItems(nodes);
        _pendingHighlightPaths.Clear();
    }

    private void HighlightQueuedItems(IEnumerable<WorkspaceNodeViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            if (_pendingHighlightPaths.Contains(NormalizePath(node.FullPath)))
            {
                node.StartHighlight();
            }

            if (node.IsFolder && node.Children.Count > 0)
            {
                HighlightQueuedItems(node.Children);
            }
        }
    }

    private static int CountNodes(IEnumerable<WorkspaceNodeViewModel> nodes)
    {
        var total = 0;

        foreach (var node in nodes)
        {
            total += 1;

            if (node.IsFolder)
            {
                total += CountNodes(node.Children);
            }
        }

        return total;
    }
}
