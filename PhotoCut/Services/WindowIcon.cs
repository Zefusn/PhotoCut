using Microsoft.UI.Xaml;
using System.IO;

namespace PhotoCut.Services;

/// <summary>
/// 为窗口设置应用图标。未打包（unpackaged）的 WinUI 3 应用如果不显式设置，
/// 标题栏/任务栏/Alt-Tab 会显示系统默认图标，所以每个新建窗口都要调一次。
/// </summary>
public static class WindowIcon
{
    private const string RelativePath = @"Assets\AppIcon.ico";

    public static void Apply(Window window)
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, RelativePath);
            if (!File.Exists(iconPath)) return;

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId).SetIcon(iconPath);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Set window icon failed: {ex.Message}");
        }
    }
}
