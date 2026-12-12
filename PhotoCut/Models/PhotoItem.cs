using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace PhotoCut.Models;

public enum FileFormat
{
    All,
    Jpg,
    Arw
}

public enum DateFilter
{
    All,
    Today,
    Yesterday,
    Last7Days,
    Last30Days,
    Custom
}

public enum DeleteMode
{
    RecycleBin,
    Permanent
}

public class PhotoItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private bool _isAreaSelected;
    private ImageSource? _thumbnail;

    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public DateTime DateModified { get; set; }
    public long FileSize { get; set; }
    public bool IsArw => Extension.Equals(".arw", StringComparison.OrdinalIgnoreCase);
    public bool IsJpg => Extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                          Extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    public bool HasPairedFile { get; set; }
    /// <summary>角标显示用：去掉点、统一大写（.arw → ARW）</summary>
    public string ExtensionLabel => Extension.TrimStart('.').ToUpperInvariant();
    public string? PairedFilePath { get; set; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
                // 选中角标的附加属性：模板直接绑定，虚拟化回收也不会错位
                OnPropertyChanged(nameof(SelectBadgeBackground));
                OnPropertyChanged(nameof(SelectBadgeBorder));
                OnPropertyChanged(nameof(SelectCheckVisibility));
            }
        }
    }

    // 选中角标：未选 = 半透明深底 + 白色细环；已选 = 纯白圆 + 深色对勾
    private static SolidColorBrush? _badgeOffBg;
    private static SolidColorBrush? _badgeOffBorder;
    private static SolidColorBrush? _badgeOnBg;
    private static SolidColorBrush? _badgeOnBorder;
    private static SolidColorBrush? _checkBrush;

    public SolidColorBrush SelectBadgeBackground => _isSelected
        ? (_badgeOnBg ??= new SolidColorBrush(Microsoft.UI.Colors.White))
        : (_badgeOffBg ??= new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(56, 0, 0, 0)));

    public SolidColorBrush SelectBadgeBorder => _isSelected
        ? (_badgeOnBorder ??= new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(26, 0, 0, 0)))
        : (_badgeOffBorder ??= new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(215, 255, 255, 255)));

    /// <summary>对勾颜色：白圆上的深灰（近黑），比纯黑柔和一点</summary>
    public SolidColorBrush SelectCheckBrush =>
        _checkBrush ??= new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 28, 28, 30));

    public Visibility SelectCheckVisibility => _isSelected ? Visibility.Visible : Visibility.Collapsed;

    // 当前正在预览的那张：由 code-behind 给容器挂抬升阴影（不再用蓝色描边）
    private bool _isCurrent;

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value) return;
            _isCurrent = value;
            OnPropertyChanged();
        }
    }

    public bool IsAreaSelected
    {
        get => _isAreaSelected;
        set
        {
            if (_isAreaSelected != value)
            {
                _isAreaSelected = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AreaBorderBrush));
            }
        }
    }

    // 高亮边框画刷：交给模板绑定，容器被虚拟化回收后也不会错位
    private static SolidColorBrush? _areaOnBrush;
    private static SolidColorBrush? _areaOffBrush;

    public SolidColorBrush AreaBorderBrush
    {
        get
        {
            if (_isAreaSelected)
            {
                _areaOnBrush ??= new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 0, 122, 255));
                return _areaOnBrush;
            }
            _areaOffBrush ??= new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            return _areaOffBrush;
        }
    }

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            _thumbnail = value;
            OnPropertyChanged();
        }
    }

    public string SizeText
    {
        get
        {
            if (FileSize < 1024) return $"{FileSize} B";
            if (FileSize < 1024 * 1024) return $"{FileSize / 1024.0:F1} KB";
            if (FileSize < 1024 * 1024 * 1024) return $"{FileSize / (1024.0 * 1024.0):F1} MB";
            return $"{FileSize / (1024.0 * 1024.0 * 1024.0):F1} GB";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
