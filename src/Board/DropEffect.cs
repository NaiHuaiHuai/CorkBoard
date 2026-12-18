using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CorkBoard;

/// <summary>
/// 删除动效：便签或清单从板上脱落，掉出软件窗口，一直落到屏幕外。
/// 用一个透明的小窗口带着它的画面往下掉，这样才能真正越过窗口边缘。
/// 这个窗口点不到、不抢焦点，也不出现在任务栏。
/// </summary>
public static class DropEffect
{
    private const double Gravity = 5200; // 逻辑单位/秒²

    /// <summary>必须在 view 从板上移除之前调用，否则截不到画面。</summary>
    public static (BitmapSource Image, Rect Bounds)? Capture(FrameworkElement view)
    {
        double width = view.ActualWidth, height = view.ActualHeight;
        if (width <= 0 || height <= 0 || PresentationSource.FromVisual(view) is not { CompositionTarget: { } target }) return null;

        var dpi = VisualTreeHelper.GetDpi(view);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);

        // 通过 VisualBrush 画，避开 RenderTargetBitmap 把元素在画布上的偏移也算进去的问题
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(view) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, width, height));
        bitmap.Render(visual);
        bitmap.Freeze();

        var topLeft = target.TransformFromDevice.Transform(view.PointToScreen(new Point(0, 0)));
        return (bitmap, new Rect(topLeft.X, topLeft.Y, width, height));
    }

    public static void Play(BitmapSource image, Rect bounds)
    {
        var picture = new Image { Source = image, Width = bounds.Width, Height = bounds.Height, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);

        var window = new Window
        {
            Title = "CorkBoardDrop",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            IsHitTestVisible = false,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            Left = bounds.X,
            Top = bounds.Y,
            Width = bounds.Width,
            Height = bounds.Height,
            Content = picture,
        };
        window.Show();

        // 鼠标穿透、不抢焦点、不进 Alt+Tab。要在 Show 之后设置，否则 WPF 显示窗口时会覆盖掉
        var handle = new WindowInteropHelper(window).Handle;
        SetWindowLongPtr(handle, GwlExStyle, GetWindowLongPtr(handle, GwlExStyle) | WsExTransparent | WsExNoActivate | WsExToolWindow);

        // 落到所有屏幕的最下方之外才结束
        double floor = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            double t = clock.Elapsed.TotalSeconds;
            double top = bounds.Y + 0.5 * Gravity * t * t;
            if (top > floor || t > 2)
            {
                timer.Stop();
                window.Close();
                return;
            }
            window.Top = top;
        };
        timer.Start();
    }

    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern long GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern long SetWindowLongPtr(IntPtr hWnd, int index, long value);
}
