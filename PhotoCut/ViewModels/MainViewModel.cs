using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using PhotoCut.Models;
using PhotoCut.Services;

namespace PhotoCut.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly FileService _fileService = new();

    private string _folderPath = string.Empty;
    private bool _isLoading;
    private int _totalCount;
    private int _selectedCount;
    private FileFormat _selectedFormat = FileFormat.All;
    private DateFilter _selectedDateFilter = DateFilter.All;
    private DateTimeOffset _customDateStart = DateTimeOffset.Now.AddDays(-7);
    private DateTimeOffset _customDateEnd = DateTimeOffset.Now;
    private PhotoItem? _selectedPhoto;

    public string FolderPath
    {
        get => _folderPath;
        set { _folderPath = value; OnPropertyChanged(); }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public int TotalCount
    {
        get => _totalCount;
        set { _totalCount = value; OnPropertyChanged(); }
    }

    /// <summary>当前文件夹扫描到的全部照片数（不受筛选影响），用于「显示 X / 共 Y」</summary>
    public int SourceCount => _allPhotos.Count;

    public int SelectedCount
    {
        get => _selectedCount;
        set { _selectedCount = value; OnPropertyChanged(); }
    }

    public FileFormat SelectedFormat
    {
        get => _selectedFormat;
        set { _selectedFormat = value; OnPropertyChanged(); }
    }

    public DateFilter SelectedDateFilter
    {
        get => _selectedDateFilter;
        set { _selectedDateFilter = value; OnPropertyChanged(); }
    }

    public DateTimeOffset CustomDateStart
    {
        get => _customDateStart;
        set { _customDateStart = value; OnPropertyChanged(); }
    }

    public DateTimeOffset CustomDateEnd
    {
        get => _customDateEnd;
        set { _customDateEnd = value; OnPropertyChanged(); }
    }

    public PhotoItem? SelectedPhoto
    {
        get => _selectedPhoto;
        set
        {
            if (ReferenceEquals(_selectedPhoto, value)) return;
            if (_selectedPhoto != null) _selectedPhoto.IsCurrent = false;
            _selectedPhoto = value;
            if (_selectedPhoto != null) _selectedPhoto.IsCurrent = true;
            OnPropertyChanged();
        }
    }

    public BulkObservableCollection<PhotoItem> Photos { get; } = new();
    private List<PhotoItem> _allPhotos = new();

    // 框选区域模式
    private bool _isInLocalView;
    private List<PhotoItem> _areaSelectedPhotos = new();

    public bool IsInLocalView
    {
        get => _isInLocalView;
        set { _isInLocalView = value; OnPropertyChanged(); }
    }

    public int AreaSelectedCount => _areaSelectedPhotos.Count;

    public async Task LoadPhotosAsync()
    {
        if (string.IsNullOrEmpty(FolderPath)) return;

        IsLoading = true;
        _allPhotos.Clear();

        try
        {
            var photos = await _fileService.ScanFolderAsync(FolderPath);
            _allPhotos = photos;

            foreach (var photo in photos)
            {
                photo.PropertyChanged += OnPhotoPropertyChanged;
            }

            // 关键：换文件夹后要**立刻把当前筛选条件应用上去**。
            // 之前这里直接把全部照片塞进列表，界面显示全量、筛选控件却还停在
            // 「JPG」，用户必须先切「全部」再切回「JPG」才能看到筛选结果。
            SelectedPhoto = null;
            ApplyFilters();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Load error: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void OnPhotoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressSelectedCountUpdate) return;
        if (e.PropertyName == nameof(PhotoItem.IsSelected))
        {
            UpdateSelectedCount();
        }
    }

    /// <summary>
    /// 批量修改勾选状态时用它包住循环，避免每张照片都触发一次 O(n) 的计数统计（O(n²)）
    /// </summary>
    private bool _suppressSelectedCountUpdate;

    public void ApplyFilters()
    {
        // 切换筛选条件时清空勾选/框选状态，避免出现“看不见但已勾选”的隐藏选中项被误删
        _suppressSelectedCountUpdate = true;
        try
        {
            foreach (var photo in _allPhotos)
            {
                if (photo.IsSelected) photo.IsSelected = false;
                if (photo.IsAreaSelected) photo.IsAreaSelected = false;
            }
        }
        finally { _suppressSelectedCountUpdate = false; }

        Photos.Clear();

        var filtered = _allPhotos.AsEnumerable();

        if (SelectedFormat != FileFormat.All)
        {
            filtered = SelectedFormat == FileFormat.Arw
                ? filtered.Where(p => p.IsArw)
                : filtered.Where(p => p.IsJpg);
        }

        filtered = SelectedDateFilter switch
        {
            DateFilter.Today => filtered.Where(p => p.DateModified.Date == DateTime.Today),
            DateFilter.Yesterday => filtered.Where(p => p.DateModified.Date == DateTime.Today.AddDays(-1)),
            DateFilter.Last7Days => filtered.Where(p => p.DateModified >= DateTime.Today.AddDays(-7)),
            DateFilter.Last30Days => filtered.Where(p => p.DateModified >= DateTime.Today.AddDays(-30)),
            DateFilter.Custom => filtered.Where(p => p.DateModified >= CustomDateStart.Date &&
                                                      p.DateModified <= CustomDateEnd.Date.AddDays(1)),
            _ => filtered
        };

        var list = filtered.ToList();
        Photos.ReplaceAll(list);

        // 被你筛掉的照片不该继续占着右侧预览
        if (SelectedPhoto != null && !list.Contains(SelectedPhoto))
            SelectedPhoto = null;

        TotalCount = Photos.Count;
        UpdateSelectedCount();
        OnPropertyChanged(nameof(SourceCount));
    }

    /// <summary>
    /// 进入局部视图：只显示框选的照片，取消所有勾选
    /// </summary>
    public void EnterLocalView(List<PhotoItem> areaPhotos)
    {
        _areaSelectedPhotos = areaPhotos;
        IsInLocalView = true;

        // 取消所有勾选
        _suppressSelectedCountUpdate = true;
        try
        {
            foreach (var p in _allPhotos) p.IsSelected = false;
        }
        finally { _suppressSelectedCountUpdate = false; }

        Photos.ReplaceAll(areaPhotos);
        if (SelectedPhoto != null && !areaPhotos.Contains(SelectedPhoto))
            SelectedPhoto = null;
        TotalCount = Photos.Count;
        SelectedCount = 0;
    }

    /// <summary>
    /// 退出局部视图，返回全局视图并重新应用筛选
    /// </summary>
    public void ExitLocalView()
    {
        IsInLocalView = false;
        _areaSelectedPhotos.Clear();

        foreach (var p in _allPhotos) p.IsSelected = false;

        // 重新应用当前筛选条件
        ApplyFilters();
    }

    /// <summary>
    /// 删除局部视图中未勾选（未保留）的照片
    /// </summary>
    public async Task DeleteUnretainedAsync()
    {
        var toDeleteItems = Photos.Where(p => !p.IsSelected).ToList();
        if (toDeleteItems.Count == 0) return;

        var toDeletePaths = new HashSet<string>();
        foreach (var photo in toDeleteItems)
        {
            toDeletePaths.Add(photo.FilePath);
            if (!string.IsNullOrEmpty(photo.PairedFilePath))
                toDeletePaths.Add(photo.PairedFilePath);
        }

        var results = await _fileService.DeleteFilesAsync(toDeletePaths.ToList(), true);

        foreach (var deleted in results)
        {
            var item = Photos.FirstOrDefault(p => p.FilePath == deleted);
            if (item != null) Photos.Remove(item);

            item = _allPhotos.FirstOrDefault(p => p.FilePath == deleted);
            if (item != null) _allPhotos.Remove(item);

            item = _areaSelectedPhotos.FirstOrDefault(p => p.FilePath == deleted);
            if (item != null) _areaSelectedPhotos.Remove(item);
        }

        TotalCount = Photos.Count;
        SelectedCount = 0;
    }

    public void SelectAllItems()
    {
        _suppressSelectedCountUpdate = true;
        try
        {
            foreach (var photo in Photos) photo.IsSelected = true;
        }
        finally { _suppressSelectedCountUpdate = false; }
        UpdateSelectedCount();
    }

    public void DeselectAllItems()
    {
        _suppressSelectedCountUpdate = true;
        try
        {
            foreach (var photo in Photos) photo.IsSelected = false;
        }
        finally { _suppressSelectedCountUpdate = false; }
        UpdateSelectedCount();
    }

    public void UpdateSelectedCount()
    {
        SelectedCount = Photos.Count(p => p.IsSelected);
    }

    public async Task DeleteSelectedAsync(DeleteMode mode)
    {
        var selected = Photos.Where(p => p.IsSelected).ToList();
        if (selected.Count == 0) return;

        var toDelete = new HashSet<string>();

        foreach (var photo in selected)
        {
            toDelete.Add(photo.FilePath);
            if (!string.IsNullOrEmpty(photo.PairedFilePath))
            {
                toDelete.Add(photo.PairedFilePath);
            }
        }

        var results = await _fileService.DeleteFilesAsync(toDelete.ToList(), mode == DeleteMode.RecycleBin);

        foreach (var deleted in results)
        {
            var item = Photos.FirstOrDefault(p => p.FilePath == deleted);
            if (item != null) Photos.Remove(item);

            item = _allPhotos.FirstOrDefault(p => p.FilePath == deleted);
            if (item != null) _allPhotos.Remove(item);
        }

        TotalCount = Photos.Count;
        SelectedCount = 0;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>
/// 支持批量替换的集合：一次性填充上万条时只发一次 Reset 通知，
/// 避免逐条 Add 造成的成千上万次 UI 失效计算。
/// </summary>
public class BulkObservableCollection<T> : ObservableCollection<T>
{
    private bool _suppressNotify;

    public void ReplaceAll(IEnumerable<T> items)
    {
        _suppressNotify = true;
        try
        {
            Items.Clear();
            foreach (var item in items) Items.Add(item);
        }
        finally
        {
            _suppressNotify = false;
        }

        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
            System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
    }

    protected override void OnCollectionChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_suppressNotify) return;
        base.OnCollectionChanged(e);
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_suppressNotify) return;
        base.OnPropertyChanged(e);
    }
}
