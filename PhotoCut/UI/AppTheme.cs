using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace PhotoCut.UI;

/// <summary>
/// iOS(浅色)风格的设计令牌 + 控件工厂。
/// 只集中颜色/圆角/字体与三个基础控件（卡片、药丸按钮、分段控件），
/// 具体布局仍留在 MainWindow 里，便于按业务调整。
/// </summary>
internal static class AppTheme
{
    // ---- 颜色（对齐 iOS 系统色）----
    public static readonly SolidColorBrush PageBgBrush = new(ColorHelper.FromArgb(255, 242, 242, 247));      // systemGroupedBackground
    public static readonly SolidColorBrush CardBrush = new(Colors.White);                                     // 卡片
    public static readonly SolidColorBrush ControlFillBrush = new(ColorHelper.FromArgb(255, 242, 242, 247));   // 分段轨道 / 次级按钮
    public static readonly SolidColorBrush LabelBrush = new(ColorHelper.FromArgb(255, 28, 28, 30));            // label
    public static readonly SolidColorBrush SecondaryLabelBrush = new(ColorHelper.FromArgb(255, 142, 142, 147)); // secondaryLabel
    public static readonly SolidColorBrush TertiaryLabelBrush = new(ColorHelper.FromArgb(255, 199, 199, 204));  // tertiaryLabel
    public static readonly SolidColorBrush SeparatorBrush = new(ColorHelper.FromArgb(255, 229, 229, 234));     // separator
    public static readonly SolidColorBrush AccentBrush = new(ColorHelper.FromArgb(255, 0, 122, 255));           // systemBlue
    public static readonly SolidColorBrush AccentSoftBrush = new(ColorHelper.FromArgb(255, 234, 242, 255));     // 淡蓝底
    public static readonly SolidColorBrush DestructiveBrush = new(ColorHelper.FromArgb(255, 255, 59, 48));      // systemRed
    public static readonly SolidColorBrush WhiteBrush = new(Colors.White);
    public static readonly SolidColorBrush PreviewBgBrush = new(ColorHelper.FromArgb(255, 12, 12, 14));        // 预览区近黑
    public static readonly SolidColorBrush ThumbPlaceholderBrush = new(ColorHelper.FromArgb(255, 242, 242, 247));

    // ---- 字体：按钮文字统一雅黑加粗 ----
    /// <summary>按钮文字字体（微软雅黑）</summary>
    public static readonly FontFamily ButtonFontFamily = new("Microsoft YaHei");

    /// <summary>
    /// 按钮文字统一用「雅黑 + Bold」。
    /// 注意：内容必须自己塞 TextBlock（见 <see cref="Label"/>），
    /// 直接给 Button.Content 赋字符串会走隐式 TextBlock，既改不了字重也控制不了行高。
    /// </summary>
    public static TextBlock Label(string text, double fontSize, Brush foreground)
    {
        return new TextBlock
        {
            Text = text,
            FontFamily = ButtonFontFamily,
            FontWeight = FontWeights.Bold,
            FontSize = fontSize,
            Foreground = foreground,
            // 关键：把行高钉成字号。
            // 默认行高是字体的 ascent+descent（雅黑约 1.4em），ContentPresenter 按这个
            // 「行盒」居中，而中文字形只占上方约 0.92em，结果文字看起来整体偏下。
            // 行高 = 字号时上下留白对称，视觉才真正居中。
            LineHeight = fontSize,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
    }

    // ---- 控件尺寸：全站统一，避免出现「同一行里高度/圆角各不相同」的拼接感 ----
    /// <summary>标准控件高度（与「格式」分段控件、DatePicker 对齐）</summary>
    public const double ControlHeight = 34;
    /// <summary>标准控件圆角（圆角矩形，不是胶囊）</summary>
    public const double ControlRadius = 10;
    /// <summary>紧凑控件高度（横幅/信息栏内）</summary>
    public const double SmallHeight = 28;
    public const double SmallRadius = 8;

    private static ControlTemplate? _buttonTemplate;

    /// <summary>
    /// 按钮模板：iOS 手感的关键——不换色，只做透明度回弹（按下变暗）。
    /// 用自绘模板是为了绕开 WinUI 默认 Button 在悬停时把背景刷成浅灰、
    /// 导致强调色按钮上的白字看不清的问题。
    /// </summary>
    public static ControlTemplate ButtonTemplate => _buttonTemplate ??= (ControlTemplate)XamlReader.Load(
        """
        <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                         xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                         TargetType='Button'>
            <Grid>
                <VisualStateManager.VisualStateGroups>
                    <VisualStateGroup x:Name='CommonStates'>
                        <VisualState x:Name='Normal' />
                        <VisualState x:Name='PointerOver'>
                            <VisualState.Setters>
                                <Setter Target='Root.Opacity' Value='0.86' />
                            </VisualState.Setters>
                        </VisualState>
                        <VisualState x:Name='Pressed'>
                            <VisualState.Setters>
                                <Setter Target='Root.Opacity' Value='0.68' />
                            </VisualState.Setters>
                        </VisualState>
                        <VisualState x:Name='Disabled'>
                            <VisualState.Setters>
                                <Setter Target='Root.Opacity' Value='0.4' />
                            </VisualState.Setters>
                        </VisualState>
                    </VisualStateGroup>
                </VisualStateManager.VisualStateGroups>
                <Border x:Name='Root'
                        Background='{TemplateBinding Background}'
                        BorderBrush='{TemplateBinding BorderBrush}'
                        BorderThickness='{TemplateBinding BorderThickness}'
                        CornerRadius='{TemplateBinding CornerRadius}'
                        Padding='{TemplateBinding Padding}'>
                    <ContentPresenter Content='{TemplateBinding Content}'
                                      ContentTemplate='{TemplateBinding ContentTemplate}'
                                      HorizontalContentAlignment='{TemplateBinding HorizontalContentAlignment}'
                                      VerticalContentAlignment='{TemplateBinding VerticalContentAlignment}' />
                </Border>
            </Grid>
        </ControlTemplate>
        """);

    /// <summary>强调色实心按钮（主操作）</summary>
    public static Button AccentButton(string text, bool small = false) =>
        FieldButton(text, AccentBrush, WhiteBrush, small);

    /// <summary>危险操作按钮（红底白字）</summary>
    public static Button DestructiveButton(string text, bool small = false) =>
        FieldButton(text, DestructiveBrush, WhiteBrush, small);

    /// <summary>浅灰底按钮（次要操作）</summary>
    public static Button SoftButton(string text, bool small = false) =>
        FieldButton(text, ControlFillBrush, LabelBrush, small);

    /// <summary>无色文字按钮（iOS 的「文本按钮」，蓝色字）</summary>
    public static Button TextButton(string text, Brush? foreground = null, bool small = false) =>
        FieldButton(text, new SolidColorBrush(Colors.Transparent), foreground ?? AccentBrush, small);

    /// <summary>
    /// 按钮统一几何：标准 34 高 / 圆角 10，紧凑 28 高 / 圆角 8。
    /// 和分段控件、DatePicker 同一套圆角尺度，不会出现「一排里混着椭圆药丸」。
    /// </summary>
    private static Button FieldButton(string text, Brush background, Brush foreground, bool small)
    {
        var fontSize = small ? 12d : 13d;
        var btn = new Button
        {
            // 内容用自建 TextBlock：这样才能吃到雅黑加粗 + 固定行高
            Content = Label(text, fontSize, foreground),
            FontFamily = ButtonFontFamily,
            FontSize = fontSize,
            FontWeight = FontWeights.Bold,
            Padding = small ? new Thickness(11, 0, 11, 0) : new Thickness(14, 0, 14, 0),
            Height = small ? SmallHeight : ControlHeight,
            CornerRadius = new CornerRadius(small ? SmallRadius : ControlRadius),
            BorderThickness = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            Background = background,
            Foreground = foreground,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Template = ButtonTemplate
        };
        return btn;
    }

    /// <summary>
    /// 换掉已有按钮的文字：保持工厂给的字重/行高（直接赋字符串会退回默认字体）。
    /// 用于「全选/取消」这种文案会变的按钮。
    /// </summary>
    public static void SetButtonText(Button button, string text)
    {
        button.Content = Label(text, button.FontSize, button.Foreground);
    }

    /// <summary>白色圆角卡片</summary>
    public static Border Card(double radius = 16) => new()
    {
        Background = CardBrush,
        CornerRadius = new CornerRadius(radius)
    };

    /// <summary>1px 内缩分隔线（iOS 的分隔线是内缩的，不是通栏）</summary>
    public static Border Hairline(double inset = 14) => new()
    {
        Height = 1,
        Background = SeparatorBrush,
        Margin = new Thickness(inset, 0, inset, 0),
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    // ---- 动效 ----

    private static CubicEase EaseOut() => new() { EasingMode = EasingMode.EaseOut };

    /// <summary>透明度过渡（用于列表刷新、预览换图、横幅显隐）</summary>
    public static void FadeTo(UIElement target, double to, int ms = 180)
    {
        var sb = new Storyboard();
        var anim = new DoubleAnimation
        {
            To = to,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = EaseOut(),
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, "Opacity");
        sb.Children.Add(anim);
        sb.Begin();
    }

    /// <summary>淡入并轻微上浮（横幅类出现动效）</summary>
    public static void FadeInUp(FrameworkElement target, double fromY = 10, int ms = 220)
    {
        var sb = new Storyboard();

        var fade = new DoubleAnimation
        {
            To = 1,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = EaseOut(),
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(fade, target);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);

        var slide = new DoubleAnimation
        {
            From = fromY,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = EaseOut(),
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(slide, target);
        Storyboard.SetTargetProperty(slide, "(UIElement.RenderTransform).(TranslateTransform.Y)");
        sb.Children.Add(slide);

        target.RenderTransform = new TranslateTransform();
        target.Opacity = 0;
        sb.Begin();
    }
}

/// <summary>
/// iOS 风格分段控件：浅灰轨道 + 白色滑块，滑块在选项间滑动过渡。
/// 选中项文字变粗变深，未选中为次级灰。
/// </summary>
internal sealed class SegmentedControl : Grid
{
    private readonly Border _thumb;
    private readonly List<Button> _buttons = new();
    private readonly List<TextBlock> _labels = new();
    private int _selectedIndex;
    private bool _suppress;

    public event Action<int>? Changed;

    public SegmentedControl(IReadOnlyList<string> items, int selectedIndex = 0)
    {
        Height = AppTheme.ControlHeight;
        _selectedIndex = Math.Clamp(selectedIndex, 0, Math.Max(0, items.Count - 1));

        var inner = new Grid();
        for (int i = 0; i < items.Count; i++)
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _thumb = new Border
        {
            Background = AppTheme.CardBrush,
            CornerRadius = new CornerRadius(8),
            // 位置变化时由系统补一帧滑动动画，接近 iOS 分段控件的手感
            Transitions = new TransitionCollection { new RepositionThemeTransition() },
            Shadow = null
        };
        Grid.SetColumn(_thumb, _selectedIndex);
        inner.Children.Add(_thumb);

        for (int i = 0; i < items.Count; i++)
        {
            var idx = i;
            // 文字用统一的雅黑加粗 Label（行高钉成字号，竖直方向才真居中）
            var label = AppTheme.Label(items[i], 13, AppTheme.SecondaryLabelBrush);
            var btn = new Button
            {
                Content = label,
                FontFamily = AppTheme.ButtonFontFamily,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                MinWidth = 0,
                MinHeight = 0,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                Foreground = AppTheme.SecondaryLabelBrush,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Template = AppTheme.ButtonTemplate
            };
            btn.Click += (_, _) => SetIndex(idx, raise: true);
            _buttons.Add(btn);
            _labels.Add(label);
            Grid.SetColumn(btn, i);
            inner.Children.Add(btn);
        }

        var track = new Border
        {
            Background = AppTheme.ControlFillBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(2),
            Child = inner
        };
        Children.Add(track);

        UpdateVisuals();
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set => SetIndex(value, raise: false);
    }

    private void SetIndex(int index, bool raise)
    {
        if (index < 0 || index >= _buttons.Count) return;
        var changed = _selectedIndex != index;
        _selectedIndex = index;
        UpdateVisuals();
        if (changed && raise && !_suppress) Changed?.Invoke(index);
    }

    /// <summary>禁用态：整组降透明度并拦截输入（本地视图里不允许改筛选）</summary>
    public void SetEnabled(bool enabled)
    {
        // Grid(UIElement) 没有 IsEnabled，只能逐个禁用子按钮 + 整体降透明度
        Opacity = enabled ? 1 : 0.4;
        foreach (var b in _buttons) b.IsEnabled = enabled;
    }

    private void UpdateVisuals()
    {
        _suppress = true;
        try
        {
            Grid.SetColumn(_thumb, _selectedIndex);
            for (int i = 0; i < _buttons.Count; i++)
            {
                // 全部雅黑加粗，选中/未选中只靠颜色区分，字重不再跳变
                _labels[i].Foreground = i == _selectedIndex ? AppTheme.LabelBrush : AppTheme.SecondaryLabelBrush;
            }
        }
        finally { _suppress = false; }
    }
}
