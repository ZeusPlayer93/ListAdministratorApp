using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Avalonia.Threading;
using System;
using ListsAdministratorApp.ViewModels;

namespace ListsAdministratorApp.Views;

public partial class MainWindow : Window
{
    private const double SidebarExpandedWidth = 360;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += HandleDataContextChanged;
        Closed += HandleClosed;
        AddHandler(TreeViewItem.ExpandedEvent, HandleTreeItemExpanded, RoutingStrategies.Bubble);
        AddHandler(TreeViewItem.CollapsedEvent, HandleTreeItemCollapsed, RoutingStrategies.Bubble);
        AddHandler(PointerPressedEvent, WorkspacePointerPressed, RoutingStrategies.Bubble, true);
    }

    private void HandleClosed(object? sender, EventArgs e)
    {
        DataContextChanged -= HandleDataContextChanged;
        UnsubscribeFromViewModel();
        RemoveHandler(TreeViewItem.ExpandedEvent, HandleTreeItemExpanded);
        RemoveHandler(TreeViewItem.CollapsedEvent, HandleTreeItemCollapsed);
        RemoveHandler(PointerPressedEvent, WorkspacePointerPressed);
        Closed -= HandleClosed;
        (DataContext as IDisposable)?.Dispose();
    }

    private MainWindowViewModel? _currentViewModel;

    private void HandleDataContextChanged(object? sender, EventArgs e)
    {
        UnsubscribeFromViewModel();
        if (DataContext is MainWindowViewModel vm)
        {
            _currentViewModel = vm;
            _currentViewModel.ScrollToItemRequested += HandleScrollToItemRequested;
            _currentViewModel.PropertyChanged += HandleViewModelPropertyChanged;
            UpdateSidebarColumnWidth(vm);
        }
    }

    private void UnsubscribeFromViewModel()
    {
        if (_currentViewModel is not null)
        {
            _currentViewModel.ScrollToItemRequested -= HandleScrollToItemRequested;
            _currentViewModel.PropertyChanged -= HandleViewModelPropertyChanged;
            _currentViewModel = null;
        }
    }

    private void HandleViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not MainWindowViewModel vm)
        {
            return;
        }

        if (e.PropertyName is nameof(MainWindowViewModel.IsSidebarVisible) or nameof(MainWindowViewModel.SidebarWidth))
        {
            UpdateSidebarColumnWidth(vm);
        }
    }

    private void UpdateSidebarColumnWidth(MainWindowViewModel vm)
    {
        if (WorkspaceLayout.ColumnDefinitions.Count == 0)
        {
            return;
        }

        WorkspaceLayout.ColumnDefinitions[0].Width = new GridLength(vm.IsSidebarVisible ? SidebarExpandedWidth : 0);
    }

    private void HandleScrollToItemRequested(object? sender, object? item)
    {
        if (item is null)
        {
            return;
        }

        _ = ScrollItemIntoViewAsync(item);
    }

    private async Task ScrollItemIntoViewAsync(object item)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (BringItemIntoView(item))
            {
                return;
            }

            await Task.Delay(40);
        }
    }

    private async void HandleTreeItemExpanded(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TreeViewItem item && item.DataContext is WorkspaceNodeViewModel node)
        {
            node.IsExpanded = true;
            await node.EnsureChildrenLoadedAsync();
        }
    }

    private void HandleTreeItemCollapsed(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TreeViewItem item && item.DataContext is WorkspaceNodeViewModel node)
        {
            node.IsExpanded = false;
        }
    }

    private void RootCardTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control control && DataContext is MainWindowViewModel vm)
        {
            vm.SetHoverState(control.DataContext, true);
        }
    }

    private void NodeCardTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control control && DataContext is MainWindowViewModel vm)
        {
            vm.SetHoverState(control.DataContext, true);
        }
    }

    private async void RootCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        await BeginInlineRenameFromSender(sender);
    }

    private async void NodeCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        await BeginInlineRenameFromSender(sender);
    }

    private async Task BeginInlineRenameFromSender(object? sender)
    {
        if (sender is not Control control || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        vm.BeginInlineRename(control.DataContext);
        await FocusRenameBoxAsync(control);
    }

    private async Task FocusRenameBoxAsync(Control control)
    {
        await Task.Yield();
        var editor = control.GetVisualDescendants()
            .OfType<TextBox>()
            .FirstOrDefault(textBox => textBox.IsVisible);

        if (editor is null)
        {
            return;
        }

        editor.Focus();
        editor.SelectAll();
    }

    private async void InlineRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Control control || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await vm.CommitInlineRenameAsync(control.DataContext);
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            vm.CancelInlineRename(control.DataContext);
        }
    }

    private async void InlineRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control control || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (control.DataContext is WorkspaceRootViewModel root && root.IsRenaming)
        {
            await vm.CommitInlineRenameAsync(root);
        }
        else if (control.DataContext is WorkspaceNodeViewModel node && node.IsRenaming)
        {
            await vm.CommitInlineRenameAsync(node);
        }
    }

    private void RootCardDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = HasDroppedPaths(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void RootCardDrop(object? sender, DragEventArgs e)
    {
        await DropFilesAsync(sender, e);
    }

    private void NodeCardDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = HasDroppedPaths(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void NodeCardDrop(object? sender, DragEventArgs e)
    {
        await DropFilesAsync(sender, e);
    }

    private void WorkspaceDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = HasDroppedPaths(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void WorkspaceDrop(object? sender, DragEventArgs e)
    {
        await DropFilesAsync(sender, e);
    }

    private async Task DropFilesAsync(object? sender, DragEventArgs e)
    {
        if (sender is not Control control || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var droppedItems = e.DataTransfer.TryGetFiles();
        if (droppedItems is null)
        {
            return;
        }

        var paths = droppedItems
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToArray();

        if (paths.Length == 0)
        {
            return;
        }

        await vm.ImportDroppedItemsAsync(control.DataContext, paths);
    }

    private static bool HasDroppedPaths(DragEventArgs e)
    {
        var droppedItems = e.DataTransfer.TryGetFiles();
        return droppedItems is not null && droppedItems.Any(item => !string.IsNullOrWhiteSpace(item.TryGetLocalPath()));
    }

    private async void CopySelectedPathClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var path = vm.SelectedRoot?.DisplayPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            vm.SetStatusMessage("Selecciona una carpeta principal para copiar su ruta.");
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            vm.SetStatusMessage("No se pudo acceder al portapapeles.");
            return;
        }

        await clipboard.SetTextAsync(path);
        vm.SetStatusMessage($"Ruta copiada: {path}");
    }

    private void WorkspacePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (IsInsideWorkspaceItem(e.Source as Control))
        {
            return;
        }

        if (vm.SelectedNode is not null)
        {
            vm.SelectedNode = null;
        }

        vm.SelectedSearchResult = null;
        vm.ClearActionVisibility();
    }

    private void ThemeToggleClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || Application.Current is not global::ListsAdministratorApp.App app)
        {
            return;
        }

        var isLight = !vm.IsLightTheme;
        app.SetThemeVariant(isLight ? ThemeVariant.Light : ThemeVariant.Dark);
        vm.SetThemeVariant(isLight);
    }

    private async void SearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        e.Handled = true;
        if (vm.SearchCommand.CanExecute(null))
        {
            await vm.SearchCommand.ExecuteAsync(null);
        }
    }

    private async void SearchResultDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control control || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        e.Handled = true;
        await vm.OpenSearchResultCommand.ExecuteAsync(control.DataContext as SearchResultViewModel);
    }

    private void SortByNameAscendingClick(object? sender, RoutedEventArgs e) => SetSortMode(WorkspaceSortMode.NameAscending);

    private void SortByNameDescendingClick(object? sender, RoutedEventArgs e) => SetSortMode(WorkspaceSortMode.NameDescending);

    private void SortByTypeClick(object? sender, RoutedEventArgs e) => SetSortMode(WorkspaceSortMode.TypeAscending);

    private void SortByModifiedClick(object? sender, RoutedEventArgs e) => SetSortMode(WorkspaceSortMode.ModifiedDescending);

    private void SetSortMode(WorkspaceSortMode sortMode)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        vm.SetSortMode(sortMode);
    }

    private static bool IsInsideWorkspaceItem(Control? control)
    {
        if (control is null)
        {
            return false;
        }

        if (control.DataContext is WorkspaceNodeViewModel || control.DataContext is WorkspaceRootViewModel)
        {
            return true;
        }

        return control.GetVisualAncestors()
            .OfType<Control>()
            .Any(ancestor => ancestor.DataContext is WorkspaceNodeViewModel || ancestor.DataContext is WorkspaceRootViewModel);
    }

    private bool BringItemIntoView(object item)
    {
        var control = this.GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(candidate => ReferenceEquals(candidate.DataContext, item));

        if (control is null)
        {
            return false;
        }

        control.BringIntoView();
        return true;
    }
}
