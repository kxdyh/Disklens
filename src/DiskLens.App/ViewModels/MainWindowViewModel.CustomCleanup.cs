using System.Collections.Frozen;
using System.IO;
using System.Text.Json;
using DiskLens.App.Infrastructure;
using DiskLens.App.Services.SafeCleanup;
using DiskLens.Core.Models;

namespace DiskLens.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private readonly CustomCleanupStore _customCleanupStore = new();
    private Dictionary<string, CustomCleanupEntry>? _customCleanupSelection;
    private bool _isSavingCustomCleanupSelection;

    private bool _batchDeleteSelection;
    public bool IsBatchDeleteSelectionMode => IsCustomCleanupSelectionMode && _batchDeleteSelection;
    public bool IsAddToListSelectionMode => IsCustomCleanupSelectionMode && !_batchDeleteSelection;
    public bool CanReviewBatchDelete => IsBatchDeleteSelectionMode && CanChooseCustomCleanupItems && CustomCleanupSelectionCount > 0;
    internal IReadOnlyList<CustomCleanupEntry> BatchDeleteEntries() => CanReviewBatchDelete
        ? _customCleanupSelection!.Values.ToArray() : [];
    public RelayCommand BeginBatchDeleteSelectionCommand { get; private set; } = null!;
    public bool IsCustomCleanupSelectionMode => _customCleanupSelection is not null;
    public IReadOnlySet<string>? CustomCleanupSelectedPaths { get; private set; }
    public int CustomCleanupSelectionCount => _customCleanupSelection?.Count ?? 0;
    public RelayCommand BeginCustomCleanupSelectionCommand { get; private set; } = null!;
    public RelayCommand ToggleCustomCleanupSelectionCommand { get; private set; } = null!;
    public AsyncRelayCommand SaveCustomCleanupSelectionCommand { get; private set; } = null!;
    public RelayCommand CancelCustomCleanupSelectionCommand { get; private set; } = null!;

    private bool CanChooseCustomCleanupItems => !_isDisposed && ScanRoot is not null && CanNavigateVisualTree
        && !IsAnalyzing && !IsReanalysisSelectionMode && !_isSavingCustomCleanupSelection;

    private void InitializeCustomCleanupSelection()
    {
        RelayCommand Begin(bool batchDelete) => new(() =>
        {
            _batchDeleteSelection = batchDelete;
            _customCleanupSelection = new(StringComparer.OrdinalIgnoreCase);
            NotifyCustomCleanupSelectionChanged();
        }, () => CanChooseCustomCleanupItems && !IsCustomCleanupSelectionMode);
        BeginCustomCleanupSelectionCommand = Begin(false);
        BeginBatchDeleteSelectionCommand = Begin(true);
        ToggleCustomCleanupSelectionCommand = new RelayCommand(ToggleCustomCleanupSelection,
            parameter => CanChooseCustomCleanupItems && IsCustomCleanupSelectionMode && GetCustomCleanupEntry(parameter) is not null);
        SaveCustomCleanupSelectionCommand = new AsyncRelayCommand(SaveCustomCleanupSelectionAsync,
            () => IsAddToListSelectionMode && CanChooseCustomCleanupItems && CustomCleanupSelectionCount > 0);
        CancelCustomCleanupSelectionCommand = new RelayCommand(ResetCustomCleanupSelection,
            () => IsCustomCleanupSelectionMode && !_isSavingCustomCleanupSelection);
    }

    private CustomCleanupEntry? GetCustomCleanupEntry(object? parameter) =>
        parameter is string path && _scanNodeIndex.FindNode(path) is { } node && !IsAggregateNode(node)
        && !DisplayNodeMetadata.IsOverflow(node) && !node.Attributes.HasFlag(FileAttributes.ReparsePoint)
        && (!IsBatchDeleteSelectionMode || CanRecycleNode(node))
        && _customCleanupStore.CanSave(node.Path) ? new(node.Path, node.IsDirectory) : null;

    private void ToggleCustomCleanupSelection(object? parameter)
    {
        if (_customCleanupSelection is not { } selection || GetCustomCleanupEntry(parameter) is not { } entry) return;
        if (!selection.Remove(entry.Path)) selection.Add(entry.Path, entry);
        NotifyCustomCleanupSelectionChanged();
    }

    private async Task SaveCustomCleanupSelectionAsync()
    {
        if (_customCleanupSelection is not { } selection) return;
        var entries = selection.Values.ToArray();
        _isSavingCustomCleanupSelection = true;
        RaiseCustomCleanupCommands();
        try
        {
            var added = await _customCleanupStore.AddAsync(entries);
            if (!ReferenceEquals(_customCleanupSelection, selection)) return;
            ResetCustomCleanupSelection();
            StatusText = added > 0 ? L.F($"已将 {added:N0} 项加入清理清单。") : L.T("所选项目已在清理清单中。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (ReferenceEquals(_customCleanupSelection, selection))
                StatusText = L.T("无法保存清理清单，请重试。");
        }
        finally
        {
            _isSavingCustomCleanupSelection = false;
            RaiseCustomCleanupCommands();
        }
    }

    private void ResetCustomCleanupSelection()
    {
        if (_customCleanupSelection is null) return;
        _customCleanupSelection = null;
        NotifyCustomCleanupSelectionChanged();
    }

    private void NotifyCustomCleanupSelectionChanged()
    {
        CustomCleanupSelectedPaths = _customCleanupSelection?.Keys.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        OnPropertyChanged(nameof(IsCustomCleanupSelectionMode));
        OnPropertyChanged(nameof(IsBatchDeleteSelectionMode));
        OnPropertyChanged(nameof(IsAddToListSelectionMode));
        OnPropertyChanged(nameof(CustomCleanupSelectedPaths));
        OnPropertyChanged(nameof(CustomCleanupSelectionCount));
        OnPropertyChanged(nameof(IsTreemapContextMenuEnabled));
        RaiseCustomCleanupCommands();
        ReanalyzeWithoutMemoryCommand?.RaiseCanExecuteChanged();
        AnalyzeCommand?.RaiseCanExecuteChanged();
    }

    private void RaiseCustomCleanupCommands()
    {
        OnPropertyChanged(nameof(CanReviewBatchDelete));
        BeginBatchDeleteSelectionCommand?.RaiseCanExecuteChanged();
        BeginCustomCleanupSelectionCommand?.RaiseCanExecuteChanged();
        ToggleCustomCleanupSelectionCommand?.RaiseCanExecuteChanged();
        SaveCustomCleanupSelectionCommand?.RaiseCanExecuteChanged();
        CancelCustomCleanupSelectionCommand?.RaiseCanExecuteChanged();
    }
}
