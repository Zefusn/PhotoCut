using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Shapes;
using PhotoCut.Models;
using PhotoCut.Services;
using PhotoCut.UI;
using PhotoCut.ViewModels;
using Windows.Foundation;
using Microsoft.UI.Xaml.Media.Animation;

namespace PhotoCut;

public sealed partial class MainWindow : Window
{
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    private const int SW_MAXIMIZE = 3;

    private readonly MainViewModel _viewModel = new();
    private readonly ImageService _imageService = new();

    // UI 控件
    private TextBlock _folderPathText = null!;
    private TextBlock _totalCountText = null!;
    private TextBlock _selectedCountText = null!;
    private Button _deleteButton = null!;
    private ProgressRing _loadingRing = null!;
    private GridView _photoGridView = null!;
    private TextBlock _emptyMessage = null!;
    private SegmentedControl _formatSeg = null!;
    private Button _dateFilterBtn = null!;
    private TextBlock _dateFilterLabel = null!;
    private int _dateFilterIndex;
    private StackPanel _customDatePanel = null!;
    private DatePicker _customDateStart = null!;
    private DatePicker _customDateEnd = null!;
    private Image _previewImage = null!;
    private StackPanel _previewPlaceholder = null!;
    private Grid _previewInfoBar = null!;
    private Border _previewHairline = null!;
    private TextBlock _previewFileName = null!;
    private TextBlock _previewFileSize = null!;
    private TextBlock _previewDate = null!;

    // 框选相关
    /// <summary>覆盖在列表之上的独立交互层：隔离 GridView 自带的手势/滚动，保证框选跟手</summary>
    private Canvas _selectionLayer = null!;
    private Rectangle _selectionRect = null!;
    private Border _selectionBadge = null!;
    private TextBlock _selectionBadgeText = null!;
    private ScrollViewer? _scrollViewer;
    private DispatcherTimer? _autoScrollTimer;
    private readonly List<(PhotoItem Photo, Rect Rect)> _itemRectCache = new();
    private HashSet<PhotoItem> _liveSelection = new();
    private HashSet<PhotoItem> _baseSelection = new();
    private Point _dragStart;      // 交互层坐标
    private Point _dragCurrent;
    private bool _isDragging;
    private bool _additiveSelect;  // Shift：追加
    private bool _subtractiveSelect; // Ctrl/Alt：反选
    private bool _hasBoxSelection;
    private double _cacheScrollOffset = double.NaN;
    private int _cacheContainerCount = -1;
    private int _cacheRealizedCount = -1;
    private bool _layoutRefreshQueued;
    private bool _releasingPointer;
    /// <summary>本次拖动中“扫过”的全部照片（滚动后累加，避免滑出选框就被撤掉）</summary>
    private readonly HashSet<PhotoItem> _sweptSelection = new();
    /// <summary>本次拖动过程中列表是否滚动过</summary>
    private bool _scrolledDuringDrag;

    /// <summary>开始拖动框选的位移阈值（px）——越小越跟手</summary>
    private const double BoxDragThreshold = 3;
    private const double AutoScrollEdge = 42;
    private const double AutoScrollStep = 30;

    private List<PhotoItem> _lastAreaSelected = new();
    private Button _enterLocalBtn = null!;
    private Button _exitLocalBtn = null!;
    private Button _deleteUnretainedBtn = null!;
    private Border _localBanner = null!;
    private TextBlock _localBannerText = null!;

    // 框选模式
    private bool _isBoxSelectMode;
    private Button _boxSelectToggleBtn = null!;

    // 旋转/缩放/平移相关
    // 角度用连续值（不是 0/90/180/270），这样「旋转」可以做插值动画而不会反向转一圈
    private double _previewRotationAngle;
    private double _previewScale = 1.0;
    private double _previewOffsetX;
    private double _previewOffsetY;
    private int _previewNaturalWidth;
    private int _previewNaturalHeight;
    private Border _previewContainer = null!;
    private bool _isPreviewPanning;
    private Point _previewPanStart;
    private double _previewPanStartOffsetX;
    private double _previewPanStartOffsetY;
    private Button _rotateBtn = null!;
    private TextBlock _zoomLabel = null!;

    // 稳定的变换实例：动画必须作用在同一个 Transform 上，重建 TransformGroup 会打断动画
    private readonly ScaleTransform _previewScaleTransform = new() { ScaleX = 1, ScaleY = 1 };
    private readonly RotateTransform _previewRotateTransform = new();
    private readonly TranslateTransform _previewTranslateTransform = new();

    // 缩略图懒加载
    private readonly SemaphoreSlim _thumbSemaphore = new(6);
    private readonly HashSet<string> _pendingThumbPaths = new();
    private bool _maximizedOnce;

    public MainWindow()
    {
        InitializeComponent();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ShowWindow(hwnd, SW_MAXIMIZE);
        Title = "PhotoCut - 照片批量删除工具";

        // WinUI 在首次 Activate 后会把窗口尺寸重置回默认值，
        // 所以最大化必须在真正激活之后再补一次，否则启动时永远是小窗。
        Activated += (s, e) =>
        {
            if (_maximizedOnce) return;
            if (e.WindowActivationState == WindowActivationState.Deactivated) return;
            _maximizedOnce = true;
            ShowWindow(WinRT.Interop.WindowNative.GetWindowHandle(this), SW_MAXIMIZE);
        };

        BuildUI();

        _viewModel.PropertyChanged += (s, e) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (e.PropertyName == nameof(MainViewModel.SelectedPhoto))
                    _ = LoadPreviewAsync();
                UpdateUI();
            });
        };
        UpdateUI();

    }

    private void BuildUI()
    {
        var root = new Grid { Background = AppTheme.PageBgBrush };

        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(shell);

        // ==== 顶部：大标题一行 + 工具栏一行（选择文件夹在最左，路径紧随其后）====
        var header = new Grid { Padding = new Thickness(24, 16, 24, 10), RowSpacing = 10 };
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 第一行：大标题（左） + 计数（右）
        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock
        {
            Text = "照片整理",
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            Foreground = AppTheme.LabelBrush,
            VerticalAlignment = VerticalAlignment.Center
        });

        var headerCounts = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        _totalCountText = new TextBlock
        {
            FontSize = 12,
            Foreground = AppTheme.SecondaryLabelBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerCounts.Children.Add(_totalCountText);
        _selectedCountText = new TextBlock
        {
            FontSize = 12,
            Foreground = AppTheme.AccentBrush,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerCounts.Children.Add(_selectedCountText);
        Grid.SetColumn(headerCounts, 1);
        titleRow.Children.Add(headerCounts);
        Grid.SetRow(titleRow, 0);
        header.Children.Add(titleRow);

        // 第二行：选择文件夹（左） → 文件夹路径 → 删除选中（右）
        var toolRow = new Grid { ColumnSpacing = 12 };
        toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var selectBtn = AppTheme.AccentButton("选择文件夹");
        selectBtn.Click += SelectFolder_Click;
        toolRow.Children.Add(selectBtn);

        // 路径文案：紧跟按钮左对齐、单行截断。
        // 之前给了 MaxWidth 却没给 HorizontalAlignment，Stretch + MaxWidth 会被 XAML
        // 当作「居中」，于是路径飘到了标题下方的中间位置。
        _folderPathText = new TextBlock
        {
            Text = "未选择文件夹",
            FontSize = 12,
            Foreground = AppTheme.SecondaryLabelBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0)
        };
        Grid.SetColumn(_folderPathText, 1);
        toolRow.Children.Add(_folderPathText);

        _deleteButton = AppTheme.DestructiveButton("删除选中");
        _deleteButton.Visibility = Visibility.Collapsed;
        _deleteButton.Click += Delete_Click;
        Grid.SetColumn(_deleteButton, 2);
        toolRow.Children.Add(_deleteButton);

        Grid.SetRow(toolRow, 1);
        header.Children.Add(toolRow);

        Grid.SetRow(header, 0);
        shell.Children.Add(header);

        // ==== 主内容：左侧列表卡 + 右侧预览卡（白色卡片浮在浅灰底上）====
        var content = new Grid { Padding = new Thickness(24, 6, 24, 20), ColumnSpacing = 14 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(436) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ---------- 左侧卡片 ----------
        var listCard = AppTheme.Card();
        var listGrid = new Grid();
        listGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 局部横幅
        listGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 筛选
        listGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 列表
        listCard.Child = listGrid;

        // 局部筛选横幅（淡蓝底，非通栏，圆角内嵌）
        var bannerGrid = new Grid { ColumnSpacing = 8 };
        bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _localBannerText = new TextBlock
        {
            Text = "局部筛选",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = AppTheme.AccentBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        bannerGrid.Children.Add(_localBannerText);
        _deleteUnretainedBtn = AppTheme.DestructiveButton("删除未勾选", small: true);
        _deleteUnretainedBtn.Click += DeleteUnretained_Click;
        Grid.SetColumn(_deleteUnretainedBtn, 1);
        bannerGrid.Children.Add(_deleteUnretainedBtn);
        _exitLocalBtn = AppTheme.TextButton("返回", small: true);
        _exitLocalBtn.Click += ExitLocal_Click;
        Grid.SetColumn(_exitLocalBtn, 2);
        bannerGrid.Children.Add(_exitLocalBtn);
        _localBanner = new Border
        {
            Background = AppTheme.AccentSoftBrush,
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(14, 14, 14, 0),
            Padding = new Thickness(12, 7, 7, 7),
            Visibility = Visibility.Collapsed,
            Child = bannerGrid
        };
        Grid.SetRow(_localBanner, 0);
        listGrid.Children.Add(_localBanner);

        // 筛选区
        var filterPanel = new StackPanel { Spacing = 10, Padding = new Thickness(14, 14, 14, 10) };

        var formatRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        formatRow.Children.Add(FieldLabel("格式"));
        _formatSeg = new SegmentedControl(new[] { "全部", "JPG", "ARW" }) { Width = 186 };
        _formatSeg.Changed += idx =>
        {
            _viewModel.SelectedFormat = idx switch
            {
                1 => FileFormat.Jpg,
                2 => FileFormat.Arw,
                _ => FileFormat.All
            };
            OnFiltersChanged();
        };
        formatRow.Children.Add(_formatSeg);
        filterPanel.Children.Add(formatRow);

        var dateRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        dateRow.Children.Add(FieldLabel("日期"));
        // 与「格式」分段控件同高同圆角（34 / R10），不再是椭圆药丸
        _dateFilterBtn = AppTheme.SoftButton("全部", small: false);
        _dateFilterBtn.Width = 132;
        _dateFilterBtn.Padding = new Thickness(12, 0, 10, 0);
        _dateFilterBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _dateFilterBtn.Content = MakeDropDownContent("全部", out _dateFilterLabel);
        _dateFilterBtn.Click += DateFilterButton_Click;
        dateRow.Children.Add(_dateFilterBtn);
        filterPanel.Children.Add(dateRow);

        _customDatePanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = Visibility.Collapsed };
        _customDateStart = new DatePicker
        {
            Date = DateTimeOffset.Now.AddDays(-7),
            MinWidth = 126,
            FontSize = 13,
            CornerRadius = new CornerRadius(10),
            Background = AppTheme.ControlFillBrush,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _customDateEnd = new DatePicker
        {
            Date = DateTimeOffset.Now,
            MinWidth = 126,
            FontSize = 13,
            CornerRadius = new CornerRadius(10),
            Background = AppTheme.ControlFillBrush,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _customDateStart.DateChanged += CustomDate_Changed;
        _customDateEnd.DateChanged += CustomDate_Changed;
        _customDatePanel.Children.Add(_customDateStart);
        _customDatePanel.Children.Add(new TextBlock
        {
            Text = "至",
            FontSize = 12,
            Foreground = AppTheme.TertiaryLabelBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        _customDatePanel.Children.Add(_customDateEnd);
        filterPanel.Children.Add(_customDatePanel);

        // 操作行：全选 / 取消 / 框选 ······ 查看框选结果
        // 这一行和上面的「格式 / 日期」同高（34），三排控件左边缘和高度都对齐
        var actionRow = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var actionLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var selAllBtn = AppTheme.TextButton("全选");
        selAllBtn.Click += SelectAll_Click;
        var deselBtn = AppTheme.TextButton("取消", AppTheme.SecondaryLabelBrush);
        deselBtn.Click += DeselectAll_Click;
        _boxSelectToggleBtn = AppTheme.SoftButton("框选");
        _boxSelectToggleBtn.Click += BoxSelectToggle_Click;
        actionLeft.Children.Add(selAllBtn);
        actionLeft.Children.Add(deselBtn);
        actionLeft.Children.Add(_boxSelectToggleBtn);
        actionRow.Children.Add(actionLeft);

        _enterLocalBtn = AppTheme.AccentButton("查看框选结果");
        _enterLocalBtn.Visibility = Visibility.Collapsed;
        _enterLocalBtn.Click += EnterLocal_Click;
        Grid.SetColumn(_enterLocalBtn, 2);
        actionRow.Children.Add(_enterLocalBtn);

        filterPanel.Children.Add(actionRow);
        filterPanel.Children.Add(AppTheme.Hairline(0));
        Grid.SetRow(filterPanel, 1);
        listGrid.Children.Add(filterPanel);

        // ---------- 列表区（含框选图层） ----------
        var listArea = new Grid();
        Grid.SetRow(listArea, 2);

        _loadingRing = new ProgressRing
        {
            IsActive = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 40,
            Height = 40,
            IsHitTestVisible = false
        };
        listArea.Children.Add(_loadingRing);

        _photoGridView = new GridView
        {
            SelectionMode = ListViewSelectionMode.None,
            IsItemClickEnabled = true,
            Padding = new Thickness(10, 8, 10, 12),
            Background = AppTheme.CardBrush
        };
        _photoGridView.ItemClick += PhotoGrid_ItemClick;

        // 点击/悬停时不要出现方块高亮（缩略图本身是圆角，方块底色会漏边）
        foreach (var key in new[]
        {
            "GridViewItemBackground", "GridViewItemBackgroundPointerOver",
            "GridViewItemBackgroundPressed", "GridViewItemBackgroundSelected",
            "ListViewItemBackground", "ListViewItemBackgroundPointerOver",
            "ListViewItemBackgroundPressed", "ListViewItemBackgroundSelected"
        })
        {
            _photoGridView.Resources[key] = new SolidColorBrush(Colors.Transparent);
        }

        _photoGridView.ItemContainerStyle = (Style)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            """
            <Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                   xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                   TargetType='GridViewItem'>
                <Setter Property='Margin' Value='0' />
                <Setter Property='Padding' Value='0' />
                <Setter Property='MinWidth' Value='0' />
                <Setter Property='MinHeight' Value='0' />
                <Setter Property='CornerRadius' Value='12' />
                <Setter Property='HorizontalContentAlignment' Value='Stretch' />
                <Setter Property='VerticalContentAlignment' Value='Stretch' />
            </Style>
            """);

        var templateXaml = """
            <DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                <Grid Width='96' Height='96' Margin='3.5'>
                    <!-- 圆角裁剪：ImageBrush 作为 Border 背景，背景本身跟随 CornerRadius，
                         比“Border 包 Image”可靠（WinUI 的 Border 不会裁剪子元素） -->
                    <Border CornerRadius='12' Background='#F1F1F4'>
                        <Border.Background>
                            <ImageBrush ImageSource='{Binding Thumbnail}' Stretch='UniformToFill'
                                        AlignmentX='Center' AlignmentY='Center'/>
                        </Border.Background>
                    </Border>
                    <!-- 当前预览项的抬升阴影由 code-behind 挂在**容器**上（见 ApplyCurrentShadow）：
                         模板内元素上的 ThemeShadow 不生效，容器上的 ThemeShadow + Translation.Z 才行 -->

                    <!-- 框选高亮环：独立覆盖层，未选中时画刷透明，不会给照片镶一圈底色 -->
                    <Border CornerRadius='12' BorderThickness='2.5'
                            BorderBrush='{Binding AreaBorderBrush}' IsHitTestVisible='False'/>

                    <!-- 选中角标：纯白圆 + 深色对勾（白底在照片上更干净，也不跟蓝色高亮环抢眼） -->
                    <Grid HorizontalAlignment='Right' VerticalAlignment='Top' Margin='6' Width='22' Height='22'>
                        <Border CornerRadius='11'
                                Background='{Binding SelectBadgeBackground}'
                                BorderBrush='{Binding SelectBadgeBorder}'
                                BorderThickness='1'/>
                        <FontIcon Glyph='&#xE73E;' FontSize='12' FontWeight='SemiBold'
                                  Foreground='{Binding SelectCheckBrush}'
                                  HorizontalAlignment='Center' VerticalAlignment='Center'
                                  Visibility='{Binding SelectCheckVisibility}'/>
                        <!-- 透明覆盖层：负责点击/触摸命中，外观完全由上面的自绘图形决定 -->
                        <CheckBox IsChecked='{Binding IsSelected, Mode=TwoWay}'
                                  MinWidth='0' MinHeight='0' Width='22' Height='22'
                                  Padding='0' Opacity='0'
                                  HorizontalAlignment='Stretch' VerticalAlignment='Stretch'/>
                    </Grid>

                    <Border HorizontalAlignment='Left' VerticalAlignment='Bottom' Margin='7'
                            Padding='5,1' CornerRadius='6' Background='#8C000000'>
                        <TextBlock Text='{Binding ExtensionLabel}' FontSize='9' Foreground='White'/>
                    </Border>
                </Grid>
            </DataTemplate>
            """;
        _photoGridView.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(templateXaml);

        // 缩略图懒加载：只解码真正滚进视口的照片
        _photoGridView.ContainerContentChanging += PhotoGrid_ContainerContentChanging;
        _photoGridView.LayoutUpdated += (s, e) => QueueRectRefreshAfterLayout();
        ScrollViewer.SetHorizontalScrollBarVisibility(_photoGridView, ScrollBarVisibility.Disabled);
        listArea.Children.Add(_photoGridView);

        _emptyMessage = new TextBlock
        {
            Text = "还没有照片\n选择一个文件夹开始整理",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = AppTheme.TertiaryLabelBrush,
            FontSize = 15,
            LineHeight = 26,
            TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
            IsHitTestVisible = false
        };
        listArea.Children.Add(_emptyMessage);

        // 框选交互层置于最上层
        _selectionLayer = new Canvas
        {
            Background = new SolidColorBrush(Colors.Transparent),
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 14, 0)
        };
        _selectionRect = new Rectangle
        {
            Fill = new SolidColorBrush(ColorHelper.FromArgb(40, 0, 122, 255)),
            Stroke = new SolidColorBrush(ColorHelper.FromArgb(235, 0, 122, 255)),
            StrokeThickness = 1.2,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        _selectionLayer.Children.Add(_selectionRect);

        _selectionBadgeText = new TextBlock
        {
            Foreground = AppTheme.WhiteBrush,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold
        };
        _selectionBadge = new Border
        {
            Background = new SolidColorBrush(ColorHelper.FromArgb(240, 28, 28, 30)),
            CornerRadius = new CornerRadius(AppTheme.SmallRadius),
            Padding = new Thickness(10, 4, 10, 4),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = _selectionBadgeText
        };
        _selectionLayer.Children.Add(_selectionBadge);

        _selectionLayer.PointerPressed += SelectionLayer_PointerPressed;
        _selectionLayer.PointerMoved += SelectionLayer_PointerMoved;
        _selectionLayer.PointerReleased += SelectionLayer_PointerReleased;
        _selectionLayer.PointerCanceled += SelectionLayer_PointerCanceled;
        _selectionLayer.PointerCaptureLost += SelectionLayer_PointerCaptureLost;
        _selectionLayer.PointerWheelChanged += SelectionLayer_PointerWheelChanged;
        listArea.Children.Add(_selectionLayer);

        listGrid.Children.Add(listArea);
        Grid.SetColumn(listCard, 0);
        content.Children.Add(listCard);

        // ---------- 右侧预览卡片 ----------
        var previewCard = AppTheme.Card();
        var previewGrid = new Grid { Padding = new Thickness(12) };
        previewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        previewGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewCard.Child = previewGrid;

        _previewContainer = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = AppTheme.PreviewBgBrush,
            Child = (_previewImage = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup
                {
                    Children =
                    {
                        _previewScaleTransform,
                        _previewRotateTransform,
                        _previewTranslateTransform
                    }
                }
            })
        };
        _previewContainer.SizeChanged += (s, e) =>
        {
            UpdatePreviewClip(e.NewSize.Width, e.NewSize.Height);
            // 窗口尺寸变化后原来的平移量可能越界，重新夹紧一次
            if (_viewModel.SelectedPhoto != null && _zoomLabel != null) UpdatePreviewTransform();
        };
        _previewContainer.PointerWheelChanged += PreviewContainer_PointerWheelChanged;
        _previewContainer.PointerPressed += PreviewContainer_PointerPressed;
        _previewContainer.PointerMoved += PreviewContainer_PointerMoved;
        _previewContainer.PointerReleased += PreviewContainer_PointerReleased;
        _previewContainer.PointerCaptureLost += (s, e) => _isPreviewPanning = false;
        _previewContainer.DoubleTapped += PreviewContainer_DoubleTapped;
        Grid.SetRow(_previewContainer, 0);
        previewGrid.Children.Add(_previewContainer);

        _previewPlaceholder = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 12,
            IsHitTestVisible = false
        };
        _previewPlaceholder.Children.Add(new FontIcon
        {
            Glyph = "\uEB9F",
            FontSize = 38,
            Foreground = AppTheme.TertiaryLabelBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        _previewPlaceholder.Children.Add(new TextBlock
        {
            Text = "选择一张照片预览",
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = AppTheme.SecondaryLabelBrush,
            FontSize = 14
        });
        Grid.SetRow(_previewPlaceholder, 0);
        previewGrid.Children.Add(_previewPlaceholder);

        _previewInfoBar = new Grid
        {
            Margin = new Thickness(2, 10, 2, 2),
            ColumnSpacing = 14,
            Visibility = Visibility.Collapsed
        };
        _previewInfoBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _previewInfoBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 左：文件信息
        var infoLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        _previewFileName = new TextBlock
        {
            Foreground = AppTheme.LabelBrush,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 240
        };
        infoLeft.Children.Add(_previewFileName);
        _previewFileSize = new TextBlock
        {
            Foreground = AppTheme.SecondaryLabelBrush,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12
        };
        infoLeft.Children.Add(_previewFileSize);
        _previewDate = new TextBlock
        {
            Foreground = AppTheme.SecondaryLabelBrush,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12
        };
        infoLeft.Children.Add(_previewDate);
        infoLeft.Children.Add(new TextBlock
        {
            Text = "拖拽平移 · 滚轮缩放 · 双击复位",
            Foreground = AppTheme.TertiaryLabelBrush,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11
        });
        _previewInfoBar.Children.Add(infoLeft);

        // 右：缩放读数 + 操作
        var infoRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        _zoomLabel = new TextBlock
        {
            Text = "100%",
            Foreground = AppTheme.SecondaryLabelBrush,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
            MinWidth = 38,
            TextAlignment = Microsoft.UI.Xaml.TextAlignment.Right
        };
        infoRight.Children.Add(_zoomLabel);

        _rotateBtn = AppTheme.SoftButton("旋转", small: true);
        _rotateBtn.Click += RotatePreview_Click;
        infoRight.Children.Add(_rotateBtn);

        var openBtn = AppTheme.SoftButton("打开位置", small: true);
        openBtn.Click += OpenFileLocation_Click;
        infoRight.Children.Add(openBtn);

        Grid.SetColumn(infoRight, 1);
        _previewInfoBar.Children.Add(infoRight);

        // 预览与信息栏之间的内缩分隔线（iOS 分隔线风格）
        _previewHairline = AppTheme.Hairline(0);
        _previewHairline.Margin = new Thickness(0, 10, 0, 0);
        _previewHairline.Visibility = Visibility.Collapsed;
        Grid.SetRow(_previewHairline, 1);
        previewGrid.Children.Add(_previewHairline);

        Grid.SetRow(_previewInfoBar, 2);
        previewGrid.Children.Add(_previewInfoBar);

        Grid.SetColumn(previewCard, 1);
        content.Children.Add(previewCard);

        Grid.SetRow(content, 1);
        shell.Children.Add(content);

        // Esc 取消框选 / Ctrl+A 全选
        // 用 KeyDown 而不是 KeyboardAccelerator：加速器会在窗口上挂一个「Esc」提示气泡，
        // 那个气泡会浮在预览区上，非常碍眼。
        root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(Root_KeyDown), true);

        Content = root;

        // 字段级小工具：筛选区的灰色小标题
        static TextBlock FieldLabel(string text) => new()
        {
            Text = text,
            FontSize = 12,
            Foreground = AppTheme.SecondaryLabelBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 34
        };
    }

    // === 框选逻辑（独立交互层实现，避免 GridView 内部手势抢占指针） ===

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            if (_isDragging)
            {
                _isDragging = false;
                StopAutoScroll();
                HideSelectionVisual();
                e.Handled = true;
            }
            if (_hasBoxSelection)
            {
                ResetBoxSelection();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Windows.System.VirtualKey.A)
        {
            var ctrl = Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control);
            if ((ctrl & Windows.UI.Core.CoreVirtualKeyStates.Down) == 0) return;
            if (_viewModel.IsInLocalView || _viewModel.Photos.Count == 0) return;

            _viewModel.SelectAllItems();
            UpdateUI();
            e.Handled = true;
        }
    }

    private void SelectionLayer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_viewModel.IsInLocalView || !_isBoxSelectMode) return;

        var point = e.GetCurrentPoint(_selectionLayer);
        if (!point.Properties.IsLeftButtonPressed) return;

        _additiveSelect = (e.KeyModifiers & Windows.System.VirtualKeyModifiers.Shift) != 0;
        _subtractiveSelect = (e.KeyModifiers & (Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Menu)) != 0;

        StopAutoScroll();
        _isDragging = false;
        _scrolledDuringDrag = false;
        _sweptSelection.Clear();
        _dragStart = point.Position;
        _dragCurrent = point.Position;

        if (!_additiveSelect && !_subtractiveSelect)
        {
            ResetBoxSelection();
            _baseSelection.Clear();
        }
        else
        {
            _baseSelection = _viewModel.Photos.Where(p => p.IsAreaSelected).ToHashSet();
        }

        RefreshItemRectCache(force: true);
        _selectionLayer.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void SelectionLayer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_viewModel.IsInLocalView || !_isBoxSelectMode) return;

        var point = e.GetCurrentPoint(_selectionLayer);
        if (!point.Properties.IsLeftButtonPressed)
        {
            // 指针在窗口外松开时补一次收尾，避免卡在“拖拽中”，
            // 同时用当前位置把最后一帧命中算完（否则末尾会漏选）
            if (_isDragging)
            {
                _dragCurrent = point.Position;
                RefreshItemRectCache(force: true);
                UpdateSelectionVisual();
                UpdateLiveSelection();
            }
            EndBoxDrag(commit: _isDragging);
            return;
        }

        _dragCurrent = point.Position;

        if (!_isDragging)
        {
            if (Math.Abs(_dragCurrent.X - _dragStart.X) < BoxDragThreshold &&
                Math.Abs(_dragCurrent.Y - _dragStart.Y) < BoxDragThreshold) return;

            _isDragging = true;
            _selectionRect.Visibility = Visibility.Visible;
            _selectionBadge.Visibility = Visibility.Visible;
            StartAutoScroll();
        }

        RefreshItemRectCache();
        UpdateSelectionVisual();
        UpdateLiveSelection();
        e.Handled = true;
    }

    private void SelectionLayer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_viewModel.IsInLocalView || !_isBoxSelectMode) return;

        _dragCurrent = e.GetCurrentPoint(_selectionLayer).Position;
        var dragged = _isDragging;

        // 关键顺序：先用“最终指针位置”补最后一帧命中，再释放指针捕获。
        // 快速拖动时最后一个 PointerMoved 往往停在松手位置之前几十像素，
        // 直接提交就会漏掉末尾那几行（下拉时最明显）。
        if (dragged)
        {
            RefreshItemRectCache(force: true);
            UpdateSelectionVisual();
            UpdateLiveSelection();
        }

        // ReleasePointerCapture 会同步触发 PointerCaptureLost，用标志位挡住它抢先提交
        _releasingPointer = true;
        try { _selectionLayer.ReleasePointerCapture(e.Pointer); }
        finally { _releasingPointer = false; }

        EndBoxDrag(commit: dragged);
        if (!dragged) CommitBoxClick(_dragStart);
        e.Handled = true;
    }

    private void SelectionLayer_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        // 手势被系统取消：回退到拖动前的状态
        foreach (var photo in _liveSelection)
        {
            if (!_baseSelection.Contains(photo)) photo.IsAreaSelected = false;
        }
        foreach (var photo in _baseSelection) photo.IsAreaSelected = true;
        _liveSelection = new HashSet<PhotoItem>(_baseSelection);
        _hasBoxSelection = _liveSelection.Count > 0;
        EndBoxDrag(commit: false);
    }

    private void SelectionLayer_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_releasingPointer) return;
        EndBoxDrag(commit: _isDragging);
    }

    private void SelectionLayer_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        // 框选图层盖住了列表，把滚轮转发给真正的滚动容器
        _scrollViewer ??= FindScrollViewer(_photoGridView);
        if (_scrollViewer == null) return;

        var delta = e.GetCurrentPoint(_selectionLayer).Properties.MouseWheelDelta;
        var target = Math.Clamp(_scrollViewer.VerticalOffset - delta * 1.5, 0, _scrollViewer.ScrollableHeight);
        var moved = Math.Abs(target - _scrollViewer.VerticalOffset) >= 0.5;
        _scrollViewer.ChangeView(null, target, null, true);
        if (moved && _isDragging) _scrolledDuringDrag = true;

        RefreshItemRectCache(force: true);
        if (_isDragging)
        {
            UpdateSelectionVisual();
            UpdateLiveSelection();
        }
        e.Handled = true;
    }

    /// <summary>统一收尾：停止自动滚动、隐藏框、必要时提交结果</summary>
    private void EndBoxDrag(bool commit)
    {
        StopAutoScroll();
        var wasDragging = _isDragging;
        _isDragging = false;
        HideSelectionVisual();
        if (commit && wasDragging) CommitBoxSelection();
    }

    private Rect CurrentSelectionRect()
    {
        var w = Math.Max(0, _selectionLayer.ActualWidth);
        var h = Math.Max(0, _selectionLayer.ActualHeight);
        var x1 = Math.Clamp(_dragStart.X, 0, w);
        var y1 = Math.Clamp(_dragStart.Y, 0, h);
        var x2 = Math.Clamp(_dragCurrent.X, 0, w);
        var y2 = Math.Clamp(_dragCurrent.Y, 0, h);
        return new Rect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    private void UpdateSelectionVisual()
    {
        var rect = CurrentSelectionRect();
        Canvas.SetLeft(_selectionRect, rect.X);
        Canvas.SetTop(_selectionRect, rect.Y);
        _selectionRect.Width = rect.Width;
        _selectionRect.Height = rect.Height;

        var w = Math.Max(0, _selectionLayer.ActualWidth);
        var h = Math.Max(0, _selectionLayer.ActualHeight);
        _selectionBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var bw = _selectionBadge.DesiredSize.Width;
        var bh = _selectionBadge.DesiredSize.Height;

        var bx = rect.X;
        var by = rect.Y - bh - 6;
        if (by < 0) by = Math.Min(rect.Bottom + 6, Math.Max(0, h - bh));
        Canvas.SetLeft(_selectionBadge, Math.Clamp(bx, 0, Math.Max(0, w - bw)));
        Canvas.SetTop(_selectionBadge, Math.Clamp(by, 0, Math.Max(0, h - bh)));
    }

    /// <summary>拖动过程中即时刷新高亮（增量更新，避免每次遍历全部条目）</summary>
    private void UpdateLiveSelection()
    {
        var rect = CurrentSelectionRect();

        var hits = new HashSet<PhotoItem>();
        foreach (var (photo, itemRect) in _itemRectCache)
        {
            if (RectsIntersect(rect, itemRect)) hits.Add(photo);
        }

        // 内容在选框底下滚动过之后，之前框住的照片会滑出选框、甚至被虚拟化回收，
        // 如果每帧只按“当前矩形”重算，那批照片就会被撤掉（下拉超过一屏就丢了）。
        // 所以一旦滚动过就转为累积语义：扫过即选中，和资源管理器的橡皮筋一致。
        HashSet<PhotoItem> dragSet;
        if (_scrolledDuringDrag)
        {
            _sweptSelection.UnionWith(hits);
            dragSet = _sweptSelection;
        }
        else
        {
            // 没滚动过：保持“框在哪就是哪”，往回缩小选框时能正常取消
            _sweptSelection.Clear();
            _sweptSelection.UnionWith(hits);
            dragSet = hits;
        }

        HashSet<PhotoItem> nowSelected;
        if (_subtractiveSelect)
        {
            nowSelected = _baseSelection.Where(p => !dragSet.Contains(p)).ToHashSet();
        }
        else if (_additiveSelect)
        {
            nowSelected = new HashSet<PhotoItem>(_baseSelection);
            nowSelected.UnionWith(dragSet);
        }
        else
        {
            nowSelected = new HashSet<PhotoItem>(dragSet);
        }

        // 只做差异更新：先撤掉上一帧多出来的，再点亮新增的
        foreach (var photo in _liveSelection)
        {
            if (!nowSelected.Contains(photo)) photo.IsAreaSelected = false;
        }
        foreach (var photo in nowSelected)
        {
            photo.IsAreaSelected = true;
        }
        _liveSelection = nowSelected;

        _hasBoxSelection = nowSelected.Count > 0;
        _selectionBadgeText.Text = $"已框选 {nowSelected.Count} 张";
    }

    private void CommitBoxSelection()
    {
        _lastAreaSelected = _viewModel.Photos.Where(p => p.IsAreaSelected).ToList();
        _hasBoxSelection = _lastAreaSelected.Count > 0;

        if (_hasBoxSelection)
        {
            AppTheme.SetButtonText(_enterLocalBtn, $"🔍 进入局部筛选 ({_lastAreaSelected.Count})");
            _enterLocalBtn.Visibility = Visibility.Visible;
        }
        else
        {
            _enterLocalBtn.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>框选模式下单击（没有拖动）：仍可点开照片预览</summary>
    private void CommitBoxClick(Point position)
    {
        RefreshItemRectCache();
        foreach (var (photo, rect) in _itemRectCache)
        {
            if (rect.Contains(position))
            {
                _viewModel.SelectedPhoto = photo;
                return;
            }
        }
    }

    private void ResetBoxSelection()
    {
        if (_hasBoxSelection)
        {
            foreach (var photo in _viewModel.Photos) photo.IsAreaSelected = false;
        }
        _hasBoxSelection = false;
        _liveSelection.Clear();
        _sweptSelection.Clear();
        _scrolledDuringDrag = false;
        _baseSelection.Clear();
        _lastAreaSelected.Clear();
        _enterLocalBtn.Visibility = Visibility.Collapsed;
        HideSelectionVisual();
    }

    private void HideSelectionVisual()
    {
        _selectionRect.Visibility = Visibility.Collapsed;
        _selectionBadge.Visibility = Visibility.Collapsed;
    }

    /// <summary>缓存当前已实体化条目的矩形（视口坐标系），滚动/布局变化时才重建</summary>
    private void RefreshItemRectCache(bool force = false)
    {
        _scrollViewer ??= FindScrollViewer(_photoGridView);
        var panel = _photoGridView.ItemsPanelRoot;
        if (panel == null) return;

        // 强制刷新前先把布局跑完：ChangeView 之后立即读 TransformToVisual 拿到的
        // 往往还是上一帧的位置，照片会被映射到错位的位置上（表现就是漏选/错选）。
        if (force)
        {
            try { _photoGridView.UpdateLayout(); } catch { }
        }

        var offset = _scrollViewer?.VerticalOffset ?? 0;
        var count = _photoGridView.Items.Count;
        var realized = panel.Children.Count;

        // 任何途径造成的滚动（边缘自动滚动、滚轮、触摸板）都在这里统一识别：
        // 只要拖动过程中列表动过，选择语义就从“矩形内”切成“扫过即选中”。
        if (_isDragging && !double.IsNaN(_cacheScrollOffset)
            && Math.Abs(offset - _cacheScrollOffset) >= 0.5)
        {
            _scrolledDuringDrag = true;
        }

        if (!force
            && Math.Abs(offset - _cacheScrollOffset) < 0.5
            && count == _cacheContainerCount
            && realized == _cacheRealizedCount
            && _itemRectCache.Count == realized) return;

        _cacheScrollOffset = offset;
        _cacheContainerCount = count;
        _cacheRealizedCount = realized;
        _itemRectCache.Clear();

        // 只遍历已实体化的容器（ItemsPanelRoot.Children 就是当前视口里的项），
        // 这样即使目录里有上万张照片，每帧的代价也只和屏幕上可见的数量有关。
        foreach (var child in panel.Children)
        {
            if (child is not FrameworkElement container) continue;
            if (_photoGridView.ItemFromContainer(container) is not PhotoItem photo) continue;

            var cw = container.ActualWidth;
            var ch = container.ActualHeight;
            if (cw <= 0 || ch <= 0) continue;

            try
            {
                var rect = container.TransformToVisual(_selectionLayer)
                                     .TransformBounds(new Rect(0, 0, cw, ch));
                _itemRectCache.Add((photo, rect));
            }
            catch
            {
                // 虚拟化过程中个别容器可能尚未挂到可视树，忽略即可
            }
        }
    }

    /// <summary>布局结束后补一次几何刷新，捞回“晚一帧才实体化”的条目</summary>
    private void QueueRectRefreshAfterLayout()
    {
        if (!_isDragging || _layoutRefreshQueued) return;

        _layoutRefreshQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _layoutRefreshQueued = false;
            if (!_isDragging) return;
            // 刚完成布局，不能再用 force（内部会 UpdateLayout 造成反复重入）
            RefreshItemRectCache();
            UpdateSelectionVisual();
            UpdateLiveSelection();
        });
    }

    private void StartAutoScroll()
    {
        _scrollViewer ??= FindScrollViewer(_photoGridView);
        if (_scrollViewer == null) return;

        if (_autoScrollTimer == null)
        {
            _autoScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            _autoScrollTimer.Tick += (s, e) => AutoScrollTick();
        }
        _autoScrollTimer.Start();
    }

    private void StopAutoScroll() => _autoScrollTimer?.Stop();

    /// <summary>拖到列表上/下边缘时自动滚动，长列表也能一次框完</summary>
    private void AutoScrollTick()
    {
        if (!_isDragging || _scrollViewer == null)
        {
            StopAutoScroll();
            return;
        }

        var h = Math.Max(1, _selectionLayer.ActualHeight);
        double delta = 0;

        if (_dragCurrent.Y < AutoScrollEdge)
        {
            delta = -AutoScrollStep * (1 - Math.Max(0, _dragCurrent.Y) / AutoScrollEdge);
        }
        else if (_dragCurrent.Y > h - AutoScrollEdge)
        {
            delta = AutoScrollStep * (1 - Math.Max(0, h - _dragCurrent.Y) / AutoScrollEdge);
        }

        if (Math.Abs(delta) < 0.5) return;

        var target = Math.Clamp(_scrollViewer.VerticalOffset + delta, 0, _scrollViewer.ScrollableHeight);
        if (Math.Abs(target - _scrollViewer.VerticalOffset) < 0.5) return;

        _scrollViewer.ChangeView(null, target, null, true);
        _scrolledDuringDrag = true;   // 滚动后改为累积语义，避免已框住的被撤掉
        RefreshItemRectCache(force: true);
        UpdateSelectionVisual();
        UpdateLiveSelection();
    }

    private static bool RectsIntersect(Rect a, Rect b)
    {
        return a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer sv) return sv;
            var result = FindScrollViewer(child);
            if (result != null) return result;
        }
        return null;
    }

    // === 局部视图 ===

    /// <summary>横幅显隐（带淡入上浮，避免硬切）</summary>
    private void ShowBanner(bool show)
    {
        if (show)
        {
            _localBanner.Visibility = Visibility.Visible;
            AppTheme.FadeInUp(_localBanner);
        }
        else
        {
            _localBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void EnterLocal_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAreaSelected.Count == 0) return;

        var areaPhotos = _lastAreaSelected.ToList();
        ResetBoxSelection();          // 先清高亮（此时 Photos 还是全局集合）
        SetBoxSelectMode(false);

        _viewModel.EnterLocalView(areaPhotos);
        RefreshItemRectCache(force: true);
        KickVisibleThumbnails();
        _localBannerText.Text = $"已选 {areaPhotos.Count} 张 · 勾选要保留的照片";
        ShowBanner(true);
        _formatSeg.SetEnabled(false);
        _dateFilterBtn.IsEnabled = false;
        _customDatePanel.Visibility = Visibility.Collapsed;
        UpdateUI();
        AppTheme.FadeTo(_photoGridView, 0.3, 1);
        AppTheme.FadeTo(_photoGridView, 1, 200);
    }

    private void ExitLocal_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ExitLocalView();
        RefreshItemRectCache(force: true);
        KickVisibleThumbnails();
        ShowBanner(false);
        _enterLocalBtn.Visibility = Visibility.Collapsed;
        _formatSeg.SetEnabled(true);
        _dateFilterBtn.IsEnabled = true;
        _customDatePanel.Visibility = _dateFilterIndex == 5 ? Visibility.Visible : Visibility.Collapsed;
        SetBoxSelectMode(false);
        ResetBoxSelection();
        UpdateUI();
    }

    private async void DeleteUnretained_Click(object sender, RoutedEventArgs e)
    {
        var unretained = _viewModel.Photos.Where(p => !p.IsSelected).ToList();
        if (unretained.Count == 0)
        {
            var infoDialog = new ContentDialog { Title = "提示", Content = "所有照片都已勾选保留，无需删除。", CloseButtonText = "确定" };
            infoDialog.XamlRoot = ((Grid)Content).XamlRoot;
            await infoDialog.ShowAsync();
            return;
        }

        var keptCount = _viewModel.Photos.Count(p => p.IsSelected);
        var dialog = new ContentDialog
        {
            Title = "确认删除",
            Content = $"将删除 {unretained.Count} 张未保留的照片（已勾选保留 {keptCount} 张）。\n同名的 JPG/ARW 会一起删除，删除后可在回收站找回。",
            PrimaryButtonText = "删除",
            SecondaryButtonText = "取消",
            DefaultButton = ContentDialogButton.Secondary
        };
        dialog.XamlRoot = ((Grid)Content).XamlRoot;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        _loadingRing.IsActive = true;
        try
        {
            await _viewModel.DeleteUnretainedAsync();
            _localBannerText.Text = $"局部筛选模式 — 剩余 {_viewModel.Photos.Count} 张照片";
            RefreshItemRectCache(force: true);
            UpdateUI();

            if (_viewModel.Photos.Count == 0)
            {
                ExitLocal_Click(sender, e);
            }
        }
        finally { _loadingRing.IsActive = false; }
    }

    // === 通用 UI ===

    private void UpdateUI()
    {
        _folderPathText.Text = string.IsNullOrEmpty(_viewModel.FolderPath) ? "未选择文件夹" : _viewModel.FolderPath;

        if (_viewModel.IsInLocalView)
            _totalCountText.Text = $"局部 {_viewModel.TotalCount} 张";
        else if (_viewModel.SourceCount > 0 && _viewModel.SourceCount != _viewModel.TotalCount)
            _totalCountText.Text = $"显示 {_viewModel.TotalCount} / 共 {_viewModel.SourceCount} 张";
        else
            _totalCountText.Text = $"共 {_viewModel.TotalCount} 张";

        _selectedCountText.Text = _viewModel.SelectedCount > 0 ? $"已选 {_viewModel.SelectedCount} 张" : string.Empty;
        AppTheme.SetButtonText(_deleteButton, _viewModel.SelectedCount > 0 ? $"删除选中 {_viewModel.SelectedCount}" : "删除选中");
        _deleteButton.Visibility = _viewModel.SelectedCount > 0 && !_viewModel.IsInLocalView ? Visibility.Visible : Visibility.Collapsed;
        _loadingRing.IsActive = _viewModel.IsLoading;
        _emptyMessage.Visibility = _viewModel.Photos.Count == 0 && !_viewModel.IsLoading ? Visibility.Visible : Visibility.Collapsed;

        // 局部视图内不允许框选
        _boxSelectToggleBtn.IsEnabled = !_viewModel.IsInLocalView;
        if (_viewModel.IsInLocalView)
        {
            SetBoxSelectMode(false);
            _enterLocalBtn.Visibility = Visibility.Collapsed;
        }

        RefreshCurrentShadow();
    }

    private async void SelectFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsInLocalView) ExitLocal_Click(sender, e);

        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        var folder = await picker.PickSingleFolderAsync();
        if (folder == null) return;

        _viewModel.FolderPath = folder.Path;

        // 换文件夹等于换一批照片：上一轮的缩略图任务全部作废
        _thumbnailLoadToken++;
        _pendingThumbPaths.Clear();

        // LoadPhotosAsync 内部会重新应用当前筛选条件（格式/日期），
        // 所以「已选 JPG 再导入新文件夹」不需要手动先切到全部再切回来
        await _viewModel.LoadPhotosAsync();
        _photoGridView.ItemsSource = _viewModel.Photos;

        ResetBoxSelection();
        SetBoxSelectMode(false);
        RefreshItemRectCache(force: true);
        UpdateUI();

        AppTheme.FadeTo(_photoGridView, 0.3, 1);
        AppTheme.FadeTo(_photoGridView, 1, 220);
        KickVisibleThumbnails();
    }

    private int _thumbnailLoadToken;

    /// <summary>
    /// 缩略图改为按需加载（配合 GridView 的 ContainerContentChanging）：
    /// 只有真正滚进视口的照片才会解码，几千张的目录也秒开。
    /// </summary>
    private void PhotoGrid_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue)
        {
            if (args.ItemContainer is FrameworkElement recycled) ApplyCurrentShadow(recycled, false);
            return;
        }
        if (args.Item is not PhotoItem photo) return;

        // 容器被实体化成新条目时，按它当前是不是「正在预览」重新决定有没有阴影
        if (args.ItemContainer is FrameworkElement container) ApplyCurrentShadow(container, photo.IsCurrent);
        StartThumbnailLoad(photo);
    }

    // === 当前预览项的抬升阴影 ===
    // 必须挂在**容器**（GridViewItem）上：同样的 ThemeShadow 放在模板内部元素上不会渲染，
    // 而容器 + Translation.Z 会正常投出柔和阴影。

    private static void ApplyCurrentShadow(FrameworkElement container, bool on)
    {
        try
        {
            container.Shadow = on ? new Microsoft.UI.Xaml.Media.ThemeShadow() : null;
            container.Translation = on
                ? new System.Numerics.Vector3(0, 0, 28)
                : System.Numerics.Vector3.Zero;
        }
        catch
        {
            // 合成层不可用时只是少一圈阴影，不影响功能
        }
    }

    /// <summary>
    /// 选中项变化后统一校正：遍历当前已实体化的容器，只让 IsCurrent 那一格有阴影。
    /// 不用逐条订阅 PropertyChanged —— 容器会被虚拟化回收，订阅容易漏挂/漏摘，
    /// 每次全量扫一遍已实体化容器（几十个）足够便宜，也不会出现「两个格子同时有阴影」。
    /// </summary>
    private void RefreshCurrentShadow()
    {
        var panel = _photoGridView.ItemsPanelRoot;
        if (panel == null) return;

        foreach (var child in panel.Children)
        {
            if (child is not FrameworkElement container) continue;
            // ItemFromContainer 拿不到条目说明容器还没绑定完（刚实体化的那一帧），
            // 此时不能把它当成「非当前项」去清阴影，否则会把 bind 时刚挂上的阴影抹掉
            if (_photoGridView.ItemFromContainer(container) is not PhotoItem photo) continue;
            ApplyCurrentShadow(container, photo.IsCurrent);
        }
    }

    private void StartThumbnailLoad(PhotoItem photo)
    {
        if (photo.Thumbnail != null) return;
        if (!_pendingThumbPaths.Add(photo.FilePath)) return;
        _ = LoadThumbnailAsync(photo);
    }

    private async Task LoadThumbnailAsync(PhotoItem photo)
    {
        var token = _thumbnailLoadToken;
        await _thumbSemaphore.WaitAsync();
        try
        {
            if (token != _thumbnailLoadToken || photo.Thumbnail != null) return;
            var thumbnail = await _imageService.LoadThumbnailAsync(photo.FilePath, photo.IsArw);
            if (token != _thumbnailLoadToken) return;
            photo.Thumbnail = thumbnail ?? await _imageService.CreatePlaceholderSource();
        }
        catch
        {
            try { photo.Thumbnail = await _imageService.CreatePlaceholderSource(); } catch { }
        }
        finally
        {
            _pendingThumbPaths.Remove(photo.FilePath);
            _thumbSemaphore.Release();
        }
    }

    /// <summary>列表刚重建后补一轮：已实体化但没触发 ContainerContentChanging 的容器</summary>
    private void KickVisibleThumbnails()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            var panel = _photoGridView.ItemsPanelRoot;
            if (panel == null) return;
            foreach (var child in panel.Children)
            {
                if (child is not FrameworkElement container) continue;
                if (_photoGridView.ItemFromContainer(container) is PhotoItem photo) StartThumbnailLoad(photo);
            }
        });
        _ = ScrollListToTopAsync();
    }

    /// <summary>
    /// 集合整体替换后 ScrollViewer 会沿用上一轮的内容锚点，
    /// 表现为「新列表一打开就停在中间、首行被切掉半截」。
    /// 单次 ChangeView 往往在布局完成前就被丢弃，所以要短暂重试。
    /// </summary>
    private async Task ScrollListToTopAsync()
    {
        _scrollViewer ??= FindScrollViewer(_photoGridView);
        if (_scrollViewer == null) return;

        for (int attempt = 0; attempt < 10; attempt++)
        {
            _scrollViewer.ChangeView(null, 0, null, true);
            await Task.Delay(40);
            if (_scrollViewer.VerticalOffset <= 0.5) return;
        }
    }

    private int _previewLoadToken;

    private Microsoft.UI.Composition.CompositionRoundedRectangleGeometry? _previewClipGeometry;

    /// <summary>
    /// 预览区圆角裁剪：XAML 的 Clip 只接受矩形几何，圆角裁剪要走合成层的几何裁剪，
    /// 否则放大/平移时图片会从圆角处"溢出"变成直角。
    /// </summary>
    private void UpdatePreviewClip(double w, double h)
    {
        if (w <= 0 || h <= 0) return;
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_previewContainer);
            var compositor = visual.Compositor;
            _previewClipGeometry ??= compositor.CreateRoundedRectangleGeometry();
            _previewClipGeometry.Size = new System.Numerics.Vector2((float)w, (float)h);
            _previewClipGeometry.CornerRadius = new System.Numerics.Vector2(12, 12);
            visual.Clip = compositor.CreateGeometricClip(_previewClipGeometry);
        }
        catch
        {
            // 合成层不可用时退回矩形裁剪（至少保证图片不会画到容器外）
            _previewContainer.Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
        }
    }

    private async Task LoadPreviewAsync()
    {
        var token = ++_previewLoadToken;
        var photo = _viewModel.SelectedPhoto;
        if (photo == null)
        {
            _previewImage.Source = null;
            _previewContainer.Visibility = Visibility.Collapsed;
            _previewPlaceholder.Visibility = Visibility.Visible;
            _previewInfoBar.Visibility = Visibility.Collapsed;
            _previewHairline.Visibility = Visibility.Collapsed;
            ResetPreviewTransform();
            _previewNaturalWidth = 0;
            _previewNaturalHeight = 0;
            return;
        }
        _previewContainer.Visibility = Visibility.Visible;
        _previewPlaceholder.Visibility = Visibility.Collapsed;
        _previewInfoBar.Visibility = Visibility.Visible;
        _previewHairline.Visibility = Visibility.Visible;
        ResetPreviewTransform();
        _isPreviewPanning = false;
        _previewFileName.Text = photo.FileName;
        _previewFileSize.Text = photo.SizeText;
        _previewDate.Text = photo.DateModified.ToString("yyyy-MM-dd HH:mm");
        try
        {
            var (image, width, height) = await _imageService.LoadFullImageWithSizeAsync(photo.FilePath, photo.IsArw);
            // 快速连点时只保留最后一次的结果，避免旧图覆盖新图
            if (token != _previewLoadToken || _viewModel.SelectedPhoto != photo) return;

            _previewNaturalWidth = width;
            _previewNaturalHeight = height;
            if (image != null)
            {
                _previewImage.Source = image;
                // 换图淡入，避免大图「啪」地闪一下
                _previewImage.Opacity = 0;
                AppTheme.FadeTo(_previewImage, 1, 200);
            }
            UpdatePreviewTransform();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Preview error: {ex.Message}"); }
    }

    private void ResetPreviewTransform()
    {
        _previewRotationAngle = 0;
        _previewScale = 1.0;
        _previewOffsetX = 0;
        _previewOffsetY = 0;
        UpdatePreviewTransform();
        _zoomLabel.Text = "100%";
    }

    private void OpenFileLocation_Click(object sender, RoutedEventArgs e)
    {
        var photo = _viewModel.SelectedPhoto;
        if (photo == null) return;
        var dir = System.IO.Path.GetDirectoryName(photo.FilePath);
        if (dir != null) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{photo.FilePath}\"");
    }

    private void PhotoGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PhotoItem photo) _viewModel.SelectedPhoto = photo;
    }

    // === 框选模式切换 ===

    private void BoxSelectToggle_Click(object sender, RoutedEventArgs e)
    {
        SetBoxSelectMode(!_isBoxSelectMode);
    }

    private void SetBoxSelectMode(bool on)
    {
        if (_isBoxSelectMode == on)
        {
            _selectionLayer.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        _isBoxSelectMode = on;

        if (on)
        {
            _boxSelectToggleBtn.Background = AppTheme.AccentBrush;
            _boxSelectToggleBtn.Foreground = AppTheme.WhiteBrush;
            AppTheme.SetButtonText(_boxSelectToggleBtn, "✓ 框选中");
            _selectionLayer.Visibility = Visibility.Visible;
            _scrollViewer ??= FindScrollViewer(_photoGridView);
        }
        else
        {
            _boxSelectToggleBtn.Background = AppTheme.ControlFillBrush;
            _boxSelectToggleBtn.Foreground = AppTheme.LabelBrush;
            AppTheme.SetButtonText(_boxSelectToggleBtn, "框选");
            _selectionLayer.Visibility = Visibility.Collapsed;
            _isDragging = false;
            StopAutoScroll();
            HideSelectionVisual();
            // 注意：这里刻意保留已框选的高亮和「查看框选结果」按钮，
            // 方便用户框完之后直接关掉模式再筛选
        }
    }

    // === 预览旋转/缩放/拖拽 ===

    private void RotatePreview_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedPhoto == null) return;
        // 累加而不是取模：动画永远走最短路径，不会「转回去一圈」
        _previewRotationAngle += 90;
        UpdatePreviewTransform(animate: true);
    }

    private void PreviewContainer_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_viewModel.SelectedPhoto == null) return;
        var delta = e.GetCurrentPoint((UIElement)sender).Properties.MouseWheelDelta;
        // 每次滚动缩放 10%，delta > 0 向上放大，< 0 向下缩小
        var factor = delta > 0 ? 1.1 : 1.0 / 1.1;
        _previewScale = Math.Clamp(_previewScale * factor, 0.1, 10.0);
        // 滚轮本身就是连续的，直接跟随最跟手；不要去补动画，否则会拖尾
        UpdatePreviewTransform();
        e.Handled = true;
    }

    private void PreviewContainer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_viewModel.SelectedPhoto == null) return;
        var point = e.GetCurrentPoint(_previewContainer);
        if (!point.Properties.IsLeftButtonPressed) return;

        _isPreviewPanning = true;
        _previewPanStart = point.Position;
        _previewPanStartOffsetX = _previewOffsetX;
        _previewPanStartOffsetY = _previewOffsetY;
        _previewContainer.CapturePointer(e.Pointer);
        // 这里刻意不标记 Handled，避免吃掉双击复位手势
    }

    private void PreviewContainer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPreviewPanning) return;

        var point = e.GetCurrentPoint(_previewContainer);
        if (!point.Properties.IsLeftButtonPressed)
        {
            _isPreviewPanning = false;
            return;
        }

        // 平移量始终由“按下时的位置”推导，夹紧后往回拖也能立刻跟手
        _previewOffsetX = _previewPanStartOffsetX + (point.Position.X - _previewPanStart.X);
        _previewOffsetY = _previewPanStartOffsetY + (point.Position.Y - _previewPanStart.Y);
        UpdatePreviewTransform();
        e.Handled = true;
    }

    private void PreviewContainer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPreviewPanning) return;
        _isPreviewPanning = false;
        _previewContainer.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    /// <summary>双击复位：回到 100% 且居中（带过渡动画）</summary>
    private void PreviewContainer_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_viewModel.SelectedPhoto == null) return;
        _previewScale = 1.0;
        _previewOffsetX = 0;
        _previewOffsetY = 0;
        UpdatePreviewTransform(animate: true);
        e.Handled = true;
    }

    /// <summary>把平移量限制在图片范围内，避免把图拖出可视区找不回来</summary>
    private void ClampPreviewOffset()
    {
        if (_previewNaturalWidth <= 0 || _previewNaturalHeight <= 0) return;

        var availW = _previewImage.ActualWidth;
        var availH = _previewImage.ActualHeight;
        if (availW <= 0 || availH <= 0) return;

        // Stretch=Uniform 后的实际显示尺寸
        var fitScale = Math.Min(availW / _previewNaturalWidth, availH / _previewNaturalHeight);
        var drawnW = _previewNaturalWidth * fitScale * _previewScale;
        var drawnH = _previewNaturalHeight * fitScale * _previewScale;

        if ((int)Math.Round(_previewRotationAngle) % 180 != 0) (drawnW, drawnH) = (drawnH, drawnW);

        var maxX = Math.Max(0, (drawnW - availW) / 2);
        var maxY = Math.Max(0, (drawnH - availH) / 2);

        _previewOffsetX = Math.Clamp(_previewOffsetX, -maxX, maxX);
        _previewOffsetY = Math.Clamp(_previewOffsetY, -maxY, maxY);
    }

    /// <summary>
    /// 应用预览变换。变换链固定为 缩放 → 旋转 → 平移（平移在末尾，单位是屏幕像素，拖拽才跟手）。
    /// animate=true 时把「缩放/旋转/平移」补成过渡动画（旋转、双击复位用）。
    /// </summary>
    private void UpdatePreviewTransform(bool animate = false)
    {
        ClampPreviewOffset();

        if (!animate)
        {
            _previewScaleTransform.ScaleX = _previewScale;
            _previewScaleTransform.ScaleY = _previewScale;
            _previewRotateTransform.Angle = _previewRotationAngle;
            _previewTranslateTransform.X = _previewOffsetX;
            _previewTranslateTransform.Y = _previewOffsetY;
        }
        else
        {
            // 先把基值落到目标上，再以「旧值 → 目标」补动画：
            // 动画结束后基值已经是目标，不会出现回跳。
            var fromScale = _previewScaleTransform.ScaleX;
            var fromAngle = _previewRotateTransform.Angle;
            var fromX = _previewTranslateTransform.X;
            var fromY = _previewTranslateTransform.Y;

            _previewScaleTransform.ScaleX = _previewScale;
            _previewScaleTransform.ScaleY = _previewScale;
            _previewRotateTransform.Angle = _previewRotationAngle;
            _previewTranslateTransform.X = _previewOffsetX;
            _previewTranslateTransform.Y = _previewOffsetY;

            var sb = new Storyboard();
            sb.Children.Add(MakeAnim(_previewScaleTransform, "ScaleX", fromScale, _previewScale, 240));
            sb.Children.Add(MakeAnim(_previewScaleTransform, "ScaleY", fromScale, _previewScale, 240));
            sb.Children.Add(MakeAnim(_previewRotateTransform, "Angle", fromAngle, _previewRotationAngle, 260));
            sb.Children.Add(MakeAnim(_previewTranslateTransform, "X", fromX, _previewOffsetX, 240));
            sb.Children.Add(MakeAnim(_previewTranslateTransform, "Y", fromY, _previewOffsetY, 240));
            sb.Begin();
        }

        _zoomLabel.Text = $"{(int)Math.Round(_previewScale * 100)}%";
    }

    private static DoubleAnimation MakeAnim(DependencyObject target, string path, double from, double to, int ms)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, path);
        return anim;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) { _viewModel.SelectAllItems(); UpdateUI(); }
    private void DeselectAll_Click(object sender, RoutedEventArgs e) { _viewModel.DeselectAllItems(); UpdateUI(); }

    /// <summary>筛选条件变化后的统一收尾：重算列表 + 轻淡入（避免整片内容瞬移）</summary>
    private void OnFiltersChanged()
    {
        _viewModel.ApplyFilters();
        RefreshItemRectCache(force: true);
        UpdateUI();
        AppTheme.FadeTo(_photoGridView, 0.35, 1);
        AppTheme.FadeTo(_photoGridView, 1, 180);
        KickVisibleThumbnails();
    }

    private static readonly string[] DateFilterLabels = { "全部", "今天", "昨天", "最近 7 天", "最近 30 天", "自定义" };

    /// <summary>iOS 式下拉：药丸按钮 + 单选菜单（比 ComboBox 更贴风格，也保证圆角底色正确）</summary>
    private void DateFilterButton_Click(object sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout { Placement = FlyoutPlacementMode.Bottom };
        for (int i = 0; i < DateFilterLabels.Length; i++)
        {
            var idx = i;
            var item = new RadioMenuFlyoutItem
            {
                Text = DateFilterLabels[i],
                GroupName = "PhotoCutDateFilter",
                IsChecked = i == _dateFilterIndex
            };
            item.Click += (_, _) => SetDateFilter(idx);
            flyout.Items.Add(item);
        }
        flyout.ShowAt(_dateFilterBtn);
    }

    private void SetDateFilter(int index)
    {
        _dateFilterIndex = index;
        _dateFilterLabel.Text = DateFilterLabels[index];
        _viewModel.SelectedDateFilter = index switch
        {
            0 => Models.DateFilter.All, 1 => Models.DateFilter.Today, 2 => Models.DateFilter.Yesterday,
            3 => Models.DateFilter.Last7Days, 4 => Models.DateFilter.Last30Days, 5 => Models.DateFilter.Custom,
            _ => Models.DateFilter.All
        };
        _customDatePanel.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;
        if (index == 5)
        {
            _viewModel.CustomDateStart = _customDateStart.Date;
            _viewModel.CustomDateEnd = _customDateEnd.Date;
        }
        OnFiltersChanged();
    }

    /// <summary>下拉按钮的内容：左文字 + 右侧 chevron</summary>
    private static Grid MakeDropDownContent(string text, out TextBlock label)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 按钮内的文字同样走统一的雅黑加粗 Label（行高钉成字号，竖直才居中）
        label = AppTheme.Label(text, 12, AppTheme.LabelBrush);
        label.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(label);

        var chevron = new FontIcon
        {
            Glyph = "\uE70D",
            FontSize = 9,
            Foreground = AppTheme.SecondaryLabelBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 1, 0, 0)
        };
        Grid.SetColumn(chevron, 1);
        grid.Children.Add(chevron);
        return grid;
    }

    private void CustomDate_Changed(object? sender, DatePickerValueChangedEventArgs e)
    {
        _viewModel.CustomDateStart = _customDateStart.Date;
        _viewModel.CustomDateEnd = _customDateEnd.Date;
        OnFiltersChanged();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var selected = _viewModel.Photos.Where(p => p.IsSelected).ToList();
        if (selected.Count == 0) return;
        var dialog = new ContentDialog { Title = "确认删除", Content = $"确定要删除选中的 {selected.Count} 张照片吗？\n同名的 JPG/ARW 文件将同步删除。", PrimaryButtonText = "删除", SecondaryButtonText = "取消", DefaultButton = ContentDialogButton.Secondary };
        dialog.XamlRoot = ((Grid)Content).XamlRoot;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _loadingRing.IsActive = true;
        try
        {
            var previewPath = _viewModel.SelectedPhoto?.FilePath;
            await _viewModel.DeleteSelectedAsync(DeleteMode.RecycleBin);

            // 正在预览的照片被删掉时清空预览，避免右边还留着已删除的图
            if (previewPath != null && _viewModel.Photos.All(p => p.FilePath != previewPath))
                _viewModel.SelectedPhoto = null;

            RefreshItemRectCache(force: true);
            UpdateUI();
        }
        finally { _loadingRing.IsActive = false; }
    }
}
