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
        dialog.FilesProcessed += paths =>
        {
            if (_workspace is null) return;
            foreach (var tab in _workspace.TaskTabs)
                tab.ViewModel.QueueCleanupRefresh(paths);
        };
        dialog.ShowDialog();
    }
}
