using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ListsAdministratorApp.ViewModels;

public sealed class WorkspaceNodeViewModel : ObservableObject
{
    private bool _isExpanded;
    private bool _showActions;
    private bool _isRenaming;
    private string _editText = string.Empty;
    private IBrush? _highlightBrush;
    private bool _highlighting;
    private bool _childrenLoaded;
    private bool _loadingChildren;
    private CancellationTokenSource? _loadChildrenCts;
    private WorkspaceSortMode _sortMode;

    private WorkspaceNodeViewModel(string fullPath, WorkspaceNodeKind kind, WorkspaceNodeViewModel? parent, WorkspaceSortMode sortMode)
    {
        FullPath = fullPath;
        Parent = parent;
        Kind = kind;
        _sortMode = sortMode;
        Name = kind == WorkspaceNodeKind.Loading ? "Cargando..." : GetDisplayName(fullPath);
        Children = new ObservableCollection<WorkspaceNodeViewModel>();
        EditText = Name;

        if (kind == WorkspaceNodeKind.Folder)
        {
            Children.Add(CreateLoading(fullPath, this));
        }
    }

    public string FullPath { get; }

    public string Name { get; }

    public string EditText
    {
        get => _editText;
        set => SetProperty(ref _editText, value);
    }

    public WorkspaceNodeKind Kind { get; }

    public bool IsLoadingItem => Kind == WorkspaceNodeKind.Loading;

    public bool IsContentItem => !IsLoadingItem;

    public WorkspaceNodeViewModel? Parent { get; }

    public ObservableCollection<WorkspaceNodeViewModel> Children { get; }

    public bool IsFolder => Kind == WorkspaceNodeKind.Folder;

    public bool IsFile => Kind == WorkspaceNodeKind.File;

    public bool Exists => IsFolder ? Directory.Exists(FullPath) : File.Exists(FullPath);

    public string KindLabel => IsLoadingItem ? "Cargando..." : IsFolder ? "Carpeta" : "Archivo";

    public bool HasChildren => Children.Count > 0;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value) && value && IsFolder)
            {
                _ = EnsureChildrenLoadedAsync();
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

    public IBrush? HighlightBrush
    {
        get => _highlightBrush;
        private set => SetProperty(ref _highlightBrush, value);
    }

    public static WorkspaceNodeViewModel Create(string fullPath, WorkspaceNodeViewModel? parent = null, WorkspaceSortMode sortMode = WorkspaceSortMode.NameAscending)
    {
        var kind = Directory.Exists(fullPath)
            ? WorkspaceNodeKind.Folder
            : WorkspaceNodeKind.File;

        return new WorkspaceNodeViewModel(fullPath, kind, parent, sortMode);
    }

    private static WorkspaceNodeViewModel CreateLoading(string fullPath, WorkspaceNodeViewModel? parent)
    {
        return new WorkspaceNodeViewModel(fullPath, WorkspaceNodeKind.Loading, parent, parent?._sortMode ?? WorkspaceSortMode.NameAscending);
    }

    public async Task EnsureChildrenLoadedAsync()
    {
        if (!IsFolder || _childrenLoaded || _loadingChildren || !Directory.Exists(FullPath))
        {
            return;
        }

        _loadingChildren = true;
        _loadChildrenCts?.Cancel();
        _loadChildrenCts?.Dispose();
        _loadChildrenCts = new CancellationTokenSource();

        try
        {
            await LoadChildrenAsync(_loadChildrenCts.Token);
            _childrenLoaded = true;
        }
        finally
        {
            _loadingChildren = false;
            _loadChildrenCts?.Dispose();
            _loadChildrenCts = null;
        }
    }

    private async Task LoadChildrenAsync(CancellationToken token)
    {
        var batch = new List<WorkspaceNodeViewModel>(128);

        await PopulateAsync(SortEntries(Directory.EnumerateDirectories(FullPath), Directory.EnumerateFiles(FullPath)), batch, token).ConfigureAwait(false);

        if (batch.Count > 0 && !token.IsCancellationRequested)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                RemoveLoadingPlaceholder();
                foreach (var item in batch)
                {
                    Children.Add(item);
                }
            });
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(RemoveLoadingPlaceholder);
        }
    }

    private IEnumerable<string> SortEntries(IEnumerable<string> directories, IEnumerable<string> files)
    {
        return _sortMode switch
        {
            WorkspaceSortMode.NameDescending => directories.OrderByDescending(GetDisplayName).Concat(files.OrderByDescending(GetDisplayName)),
            WorkspaceSortMode.TypeAscending => directories.OrderBy(GetDisplayName).Concat(files.OrderBy(path => Path.GetExtension(path)).ThenBy(GetDisplayName)),
            WorkspaceSortMode.ModifiedDescending => directories.OrderByDescending(path => Directory.GetLastWriteTimeUtc(path)).Concat(files.OrderByDescending(path => File.GetLastWriteTimeUtc(path))),
            _ => directories.OrderBy(GetDisplayName).Concat(files.OrderBy(GetDisplayName)),
        };
    }

    private async Task PopulateAsync(IEnumerable<string> entries, List<WorkspaceNodeViewModel> batch, CancellationToken token)
    {
        foreach (var path in entries)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

                batch.Add(Create(path, this, _sortMode));
            if (batch.Count >= 128)
            {
                var pending = batch.ToArray();
                batch.Clear();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    RemoveLoadingPlaceholder();
                    foreach (var item in pending)
                    {
                        Children.Add(item);
                    }
                });
                await Task.Yield();
            }
        }
    }

    private void RemoveLoadingPlaceholder()
    {
        if (Children.Count == 1 && Children[0].IsLoadingItem)
        {
            Children.Clear();
        }
        else if (Children.Count > 0 && Children[0].IsLoadingItem)
        {
            Children.RemoveAt(0);
        }
    }

    private static string GetDisplayName(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }

    public void BeginRename()
    {
        if (IsLoadingItem)
        {
            return;
        }

        EditText = Name;
        IsRenaming = true;
    }

    public void EndRename()
    {
        if (IsLoadingItem)
        {
            return;
        }

        IsRenaming = false;
        EditText = Name;
    }

    public void SetHighlight(IBrush? brush)
    {
        HighlightBrush = brush;
    }

    public void SetActionsVisible(bool visible)
    {
        ShowActions = visible && !IsLoadingItem;
    }

    public void ExpandAncestors()
    {
        Parent?.ExpandAncestors();

        if (Parent is not null && Parent.IsFolder)
        {
            Parent.IsExpanded = true;
        }
    }

    public void StartHighlight()
    {
        if (_highlighting)
        {
            return;
        }

        _highlighting = true;
        HighlightBrush = CreateHighlightBrush(0);
        _ = AnimateHighlightAsync();
    }

    private async Task AnimateHighlightAsync()
    {
        try
        {
            var duration = TimeSpan.FromSeconds(1.25);
            var steps = 24;
            for (var i = 0; i <= steps; i++)
            {
                var progress = i / (double)steps;
                await Dispatcher.UIThread.InvokeAsync(() => HighlightBrush = CreateHighlightBrush(progress));
                await Task.Delay(TimeSpan.FromMilliseconds(duration.TotalMilliseconds / steps));
            }
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => HighlightBrush = null);
            _highlighting = false;
        }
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
}
