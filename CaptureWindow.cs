using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;

namespace CorkBoard;

/// <summary>
/// 截图框选：先把整个屏幕（所有显示器）拍下来定格，盖一层变暗的画面，拖出一个框，
/// 框里恢复亮度、像素风黄框和尺寸标签。松手后在框下面写一句说明，回车就钉到板上。
/// 右键：有框时重新框选，没框时退出；Esc 退出。
/// </summary>
public sealed class CaptureWindow : Window
{
    private readonly BitmapSource _shot;
    private readonly Drawing.Rectangle _bounds;
    private readonly string _boardName;
    private readonly Action<BitmapSource, string> _done;

    private readonly Canvas _canvas = new();
    private readonly Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0x90, 0x10, 0x0A, 0x06)), IsHitTestVisible = false };
    private readonly Rectangle _outer = new() { Stroke = Pixel.Brush(0x2B1B10), StrokeThickness = 4, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Rectangle _inner = new() { Stroke = Pixel.Brush(0xF7D154), StrokeThickness = 2, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Rectangle[] _corners = new Rectangle[4];
    private readonly Border _sizeTag = new() { Background = Pixel.Brush(0x2B1B10), Padding = new Thickness(6, 1, 6, 3), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly TextBlock _sizeText = new() { Foreground = Pixel.Brush(0xFFE9C4) };
    private readonly Grid _panel = new() { Visibility = Visibility.Collapsed, Width = 380 };
    private readonly TextBox _caption;
    private readonly TextBlock _captionHint;

    private Point _start;
    private Rect _selection = Rect.Empty;
    private bool _dragging;
    private bool _finished;

    public CaptureWindow(BitmapSource shot, Drawing.Rectangle bounds, string boardName, Action<BitmapSource, string> done)
    {
        _shot = shot;
        _bounds = bounds;
        _boardName = boardName;
        _done = done;

        Title = L.T("截图");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        FontFamily = (FontFamily)Application.Current.FindResource("PixelFont");
        FontSize = 16;
        Foreground = Pixel.Ink;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Aliased);
        // 先放在原点，显示后再按物理像素铺满所有显示器
        Left = 0;
        Top = 0;
        Width = 10;
        Height = 10;

        var root = new Grid();
        var image = new Image { Source = shot, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        root.Children.Add(image);
        root.Children.Add(_canvas);
        Content = root;

        _canvas.Background = Brushes.Transparent;
        _canvas.Children.Add(_dim);
        _canvas.Children.Add(_outer);
        _canvas.Children.Add(_inner);
        for (int i = 0; i < 4; i++)
        {
            _corners[i] = new Rectangle { Width = 8, Height = 8, Fill = Pixel.Brush(0xF7D154), Stroke = Pixel.Brush(0x2B1B10), StrokeThickness = 2, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _canvas.Children.Add(_corners[i]);
        }
        _sizeTag.Child = _sizeText;
        AutomationProperties.SetAutomationId(_sizeText, "CaptureSize");
        _canvas.Children.Add(_sizeTag);

        // 顶部提示牌
        var hint = new Grid { IsHitTestVisible = false };
        hint.Children.Add(new PixelFrame { Fill = Pixel.Brush(0x8F5F37), ShadowDepth = 3, Speckle = true });
        hint.Children.Add(new TextBlock
        {
            Text = L.T($"拖动框选要贴到「{boardName}」的区域   ·   右键重选   ·   Esc 取消"),
            Foreground = Pixel.Brush(0xFFE9C4),
            Margin = new Thickness(18, 10, 22, 14),
        });
        _canvas.Children.Add(hint);
        Loaded += (_, _) =>
        {
            hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // 放在主显示器顶部中间
            var primary = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            double scale = ActualWidth / _bounds.Width;
            Canvas.SetLeft(hint, Math.Round((primary.X - _bounds.X + primary.Width / 2.0) * scale - hint.DesiredSize.Width / 2));
            Canvas.SetTop(hint, Math.Round((primary.Y - _bounds.Y) * scale + 24));
            UpdateDim();
        };

        // 说明面板：便签纸样式
        _panel.Children.Add(new PixelFrame { Fill = Pixel.Brush(0xF7E27A), ShadowDepth = 3, Speckle = true, DogEar = 6 });
        var panelBody = new StackPanel { Margin = new Thickness(14, 12, 18, 14) };
        _panel.Children.Add(panelBody);
        var inputHost = new Grid();
        _captionHint = new TextBlock { Text = L.T("写一句说明（可以不写）"), Foreground = Pixel.Muted, IsHitTestVisible = false, Margin = new Thickness(2, 0, 0, 0) };
        _caption = new TextBox { Style = Ui.Style("PixelInput"), AcceptsReturn = false, TextWrapping = TextWrapping.NoWrap };
        AutomationProperties.SetAutomationId(_caption, "CaptureCaption");
        _caption.TextChanged += (_, _) => _captionHint.Visibility = _caption.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        inputHost.Children.Add(_captionHint);
        inputHost.Children.Add(_caption);
        panelBody.Children.Add(inputHost);
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        var pin = Ui.Btn(L.T($"钉到「{Shorten(boardName, 8)}」  Enter"), Finish, Pixel.Brush(0xE8A84A), "CapturePin");
        DockPanel.SetDock(pin, Dock.Right);
        row.Children.Add(pin);
        var redo = Ui.Btn(L.T("重选"), ResetSelection, id: "CaptureRedo");
        DockPanel.SetDock(redo, Dock.Left);
        row.Children.Add(redo);
        panelBody.Children.Add(row);
        _panel.Cursor = Cursors.Arrow;
        _canvas.Children.Add(_panel);

        _canvas.MouseLeftButtonDown += OnDown;
        _canvas.MouseMove += OnMove;
        _canvas.MouseLeftButtonUp += OnUp;
        _canvas.MouseRightButtonUp += (_, e) =>
        {
            if (_panel.IsMouseOver) return;
            e.Handled = true;
            if (_selection.IsEmpty && !_dragging) Close();
            else ResetSelection();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter && _panel.Visibility == Visibility.Visible) { Finish(); e.Handled = true; }
        };
        Deactivated += (_, _) =>
        {
            // 切到别的窗口就当取消，免得一张定格画面盖在桌面上
            if (!_finished) Close();
        };
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    // ---------- 拍屏幕 ----------

    /// <summary>拍下所有显示器拼成的整块桌面（物理像素）。</summary>
    public static (BitmapSource Shot, Drawing.Rectangle Bounds) GrabScreen()
    {
        var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        using var bitmap = new Drawing.Bitmap(bounds.Width, bounds.Height, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(bitmap))
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
        IntPtr handle = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            // 转成不带透明通道的格式，存 PNG 时不会变成全透明
            var opaque = new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
            opaque.Freeze();
            return (opaque, bounds);
        }
        finally { DeleteObject(handle); }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        // 跨显示器铺开时系统会发 DPI 变化，WPF 默认会按建议尺寸缩回去，这里拦下
        source.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg == 0x02E0) handled = true; // WM_DPICHANGED
            return IntPtr.Zero;
        });
        SetWindowPos(source.Handle, new IntPtr(-1), _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, 0x0040);
    }

    // ---------- 框选 ----------

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_panel.IsMouseOver) return;
        if (e.ClickCount == 2 && !_selection.IsEmpty && _selection.Contains(e.GetPosition(_canvas)))
        {
            Finish();
            return;
        }
        _panel.Visibility = Visibility.Collapsed;
        _start = e.GetPosition(_canvas);
        _selection = new Rect(_start, _start);
        _dragging = true;
        _canvas.CaptureMouse();
        UpdateDim();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var p = e.GetPosition(_canvas);
        p.X = Math.Clamp(p.X, 0, _canvas.ActualWidth);
        p.Y = Math.Clamp(p.Y, 0, _canvas.ActualHeight);
        _selection = new Rect(_start, p);
        UpdateDim();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        _canvas.ReleaseMouseCapture();
        var pixels = ToPixels(_selection);
        if (pixels.Width < 4 || pixels.Height < 4)
        {
            ResetSelection();
            return;
        }
        ShowPanel();
    }

    private void ResetSelection()
    {
        _dragging = false;
        _selection = Rect.Empty;
        _panel.Visibility = Visibility.Collapsed;
        UpdateDim();
    }

    /// <summary>窗口坐标 → 截图里的像素。窗口按物理像素铺满，所以比例就是两者宽度之比。</summary>
    private Int32Rect ToPixels(Rect r)
    {
        if (r.IsEmpty || _canvas.ActualWidth <= 0) return Int32Rect.Empty;
        double sx = _shot.PixelWidth / _canvas.ActualWidth, sy = _shot.PixelHeight / _canvas.ActualHeight;
        int x = (int)Math.Round(r.X * sx), y = (int)Math.Round(r.Y * sy);
        int w = (int)Math.Round(r.Right * sx) - x, h = (int)Math.Round(r.Bottom * sy) - y;
        x = Math.Clamp(x, 0, _shot.PixelWidth);
        y = Math.Clamp(y, 0, _shot.PixelHeight);
        return new Int32Rect(x, y, Math.Clamp(w, 0, _shot.PixelWidth - x), Math.Clamp(h, 0, _shot.PixelHeight - y));
    }

    private void UpdateDim()
    {
        var all = new RectangleGeometry(new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight));
        bool has = !_selection.IsEmpty && _selection.Width > 0 && _selection.Height > 0;
        _dim.Data = has ? new CombinedGeometry(GeometryCombineMode.Exclude, all, new RectangleGeometry(_selection)) : all;

        var show = has ? Visibility.Visible : Visibility.Collapsed;
        _outer.Visibility = _inner.Visibility = _sizeTag.Visibility = show;
        foreach (var c in _corners) c.Visibility = show;
        if (!has) return;

        Place(_outer, _selection.X - 3, _selection.Y - 3, _selection.Width + 6, _selection.Height + 6);
        Place(_inner, _selection.X - 1, _selection.Y - 1, _selection.Width + 2, _selection.Height + 2);
        var points = new[] { _selection.TopLeft, _selection.TopRight, _selection.BottomLeft, _selection.BottomRight };
        for (int i = 0; i < 4; i++) Place(_corners[i], points[i].X - 4, points[i].Y - 4, 8, 8);

        var pixels = ToPixels(_selection);
        _sizeText.Text = $"{pixels.Width} × {pixels.Height}";
        _sizeTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double tagY = _selection.Y - _sizeTag.DesiredSize.Height - 6;
        Canvas.SetLeft(_sizeTag, Math.Round(_selection.X - 3));
        Canvas.SetTop(_sizeTag, Math.Round(tagY < 0 ? _selection.Y + 6 : tagY));
    }

    private static void Place(FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, Math.Round(x));
        Canvas.SetTop(e, Math.Round(y));
        e.Width = Math.Max(0, Math.Round(w));
        e.Height = Math.Max(0, Math.Round(h));
    }

    /// <summary>说明面板放在框的下面；下面放不下就放上面，再不行就放在框里。</summary>
    private void ShowPanel()
    {
        _panel.Visibility = Visibility.Visible;
        _panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = _panel.Width, h = _panel.DesiredSize.Height;
        double x = Math.Clamp(_selection.Right - w, 8, Math.Max(8, _canvas.ActualWidth - w - 8));
        double y = _selection.Bottom + 12;
        if (y + h > _canvas.ActualHeight - 8) y = _selection.Y - h - 12;
        if (y < 8) y = _selection.Bottom - h - 12;
        Canvas.SetLeft(_panel, Math.Round(x));
        Canvas.SetTop(_panel, Math.Round(Math.Max(8, y)));
        _caption.Focus();
    }

    private void Finish()
    {
        var pixels = ToPixels(_selection);
        if (_finished || pixels.Width < 4 || pixels.Height < 4) return;
        _finished = true;
        var crop = new CroppedBitmap(_shot, pixels);
        crop.Freeze();
        string caption = _caption.Text.Trim();

        // 面板上闪一下“钉好了”再关
        _panel.Children.Clear();
        _panel.Children.Add(new PixelFrame { Fill = Pixel.Brush(0xB9E3A0), ShadowDepth = 3 });
        _panel.Children.Add(new TextBlock { Text = L.T($"钉到「{Shorten(_boardName, 10)}」了"), Margin = new Thickness(16, 12, 20, 16) });
        _done(crop, caption);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) => { timer.Stop(); Close(); };
        timer.Start();
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
