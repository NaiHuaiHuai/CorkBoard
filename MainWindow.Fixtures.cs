using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace CorkBoard;

/// <summary>
/// 板边上的“家具”（左边的抽屉、右侧边栏的胶带座和边栏本身）跟着窗口大小等比缩放：
/// 窗口最大化时为 1（抽屉就是设计好的大小），窗口越小越小。
/// 缩放比例按 1/16 取整，像素图的格子不会忽大忽小得太厉害。
/// </summary>
public partial class MainWindow
{
    /// <summary>胶带座在全屏时比原图（56×112）放大 1.25 倍。</summary>
    private const double DispenserFullScale = 1.25;

    /// <summary>右侧边栏在全屏时的宽度（左边框还是 16）。</summary>
    private const double RailWidth = 84;

    private double FixtureScale { get; set; } = 1;

    /// <summary>窗口最大化时有多大（窗口所在显示器的工作区）。</summary>
    private Size FullWindowSize()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return new Size(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
        var screen = Forms.Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Size(screen.Width / dpi.DpiScaleX, screen.Height / dpi.DpiScaleY);
    }

    /// <summary>
    /// 按整个窗口的大小算比例（不按板面算：右侧边栏的宽度也跟着比例变，按板面算会互相影响、来回跳）。
    /// </summary>
    private void UpdateFixtureScale()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var full = FullWindowSize();
        double scale = Math.Min(ActualWidth / full.Width, ActualHeight / full.Height);
        scale = Math.Clamp(Math.Round(scale * 16) / 16, 0.375, 1);

        FixtureScale = scale;
        // 右侧边栏：加宽到能竖着放下胶带座
        double rail = Ui.Snap(Math.Max(48, RailWidth * scale));
        Frame.Padding = new Thickness(16, 0, rail, 16);

        double k = DispenserFullScale * scale;
        Dispenser.LayoutTransform = new ScaleTransform(k, k);
        double dw = 56 * k, dh = 112 * k;
        double side = Ui.Snap((rail - dw) / 2);
        double bottom = Ui.Snap(16 + 28 * scale);
        Dispenser.Margin = new Thickness(0, 0, side, bottom);
        DispenserTray.Width = Ui.Snap(dw + 12);
        DispenserTray.Height = Ui.Snap(dh + 12);
        DispenserTray.Margin = new Thickness(0, 0, Ui.Snap(side - 6), Ui.Snap(bottom - 6));
        LayoutDrawer();
    }
}
