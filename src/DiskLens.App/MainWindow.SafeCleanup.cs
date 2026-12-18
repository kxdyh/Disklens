using System.Windows;
using DiskLens.App.Models;
using DiskLens.App.Services.SafeCleanup;
using DiskLens.App.ViewModels;

namespace DiskLens.App;

public partial class MainWindow
{
    private void SafeCleanup_OnRequested(object sender, RoutedEventArgs e)
    {
        var theme = (DataContext as MainWindowViewModel)?.SelectedThemeId ?? ThemeCatalog.DefaultThemeId;
        var dialog = new SafeCleanupWindow(new SafeCleanupService(), theme) { Owner = this };
        ShowCleanupDialog(dialog);
    }

    private void BatchDelete_OnRequested(object sender, RoutedEventArgs e)
    {
        if (CreateBatchDeleteDialog() is not { } dialog) return;
        dialog.Owner = this;
        ShowCleanupDialog(dialog);
    }

    internal SafeCleanupWindow? CreateBatchDeleteDialog()
    {
        if (DataContext is not MainWindowViewModel vm || vm.BatchDeleteEntries() is not { Count: > 0 } entries) return null;
        var dialog = new SafeCleanupWindow(new SafeCleanupService(), vm.SelectedThemeId, entries);
        dialog.FilesProcessed += _ => vm.CancelCustomCleanupSelectionCommand.Execute(null);
        return dialog;
    }

    private void ShowCleanupDialog(SafeCleanupWindow dialog)
    {
        dialog.FilesProcessed += paths =>
        {
            if (_workspace is null) return;
            foreach (var tab in _workspace.TaskTabs)
                tab.ViewModel.QueueCleanupRefresh(paths);
        };
        dialog.ShowDialog();
    }
}
