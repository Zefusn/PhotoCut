using Microsoft.UI.Xaml;
using System.Diagnostics;

namespace PhotoCut;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"App constructor error: {ex}");
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "photocut_error.txt"), ex.ToString());
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            _window.Activate();
            Services.WindowIcon.Apply(_window);

            // 窗口尺寸在 Activate 之后才最终生效：用 AppWindow 呈现器直接最大化，
            // 比启动前 ShowWindow(SW_MAXIMIZE) 更可靠（不会被后续布局重置回默认大小）
            try
            {
                if (_window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
                    presenter.Maximize();
            }
            catch { }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"OnLaunched error: {ex}");
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "photocut_error.txt"), ex.ToString());
            throw;
        }
    }
}
