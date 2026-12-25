using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CorkBoard;

/// <summary>
/// 无限大底板视口：
/// - 滚轮以光标为中心缩放（0.25x ~ 2.5x）
/// - 右键按住拖动（超过 5px）或中键拖动平移动画布；原地轻点右键照常弹菜单
/// - 背景平铺软木/毛毡纹理随视口同步平移与缩放，无缝无边界
/// - 右下角像素风缩放条：缩小 / 百分比 / 放大 / 适合全部 / 1:1
/// </summary>
public partial class MainWindow
{
    public const double MinBoardZoom = 0.25;
    public const double MaxBoardZoom = 2.5;
    private const double PanThreshold = 5;

    private double _camX;
    private double _camY;
    private double _zoom = 1;
    private bool _panning;
    private bool _panCandidate;
    private MouseButton _panButton;
    private Point _panStartScreen;
    private double _panStartCamX;
    private double _panStartCamY;
    private bool _suppressContextMenu;

    private ImageBrush? _backdropBrush;
    private MatrixTransform? _backdropTransform;
    private TextBlock? _zoomReadout;
    private readonly DispatcherTimer _camSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private bool _camDirty;

    /// <summary>供 PhotoView 等子控件做世界坐标换算（缩放时拖动依然 1:1 跟手）。</summary>
    public Canvas WorldCanvas => BoardCanvas;

    /// <summary>当前画布缩放比例。</summary>
    public double BoardZoom => _zoom;

    private void InitViewport()
    {
        BuildZoomBar();

        _camSaveTimer.Tick += (_, _) => FlushCameraSave();

        BoardViewport.PreviewMouseWheel += OnViewportMouseWheel;
        BoardViewport.PreviewMouseDown += OnViewportMouseDown;
        BoardViewport.PreviewMouseMove += OnViewportMouseMove;
        BoardViewport.PreviewMouseUp += OnViewportMouseUp;
        BoardViewport.LostMouseCapture += (_, _) => EndPan();
        BoardViewport.ContextMenuOpening += (_, e) =>
        {
            if (!_suppressContextMenu) return;
            _suppressContextMenu = false;
            e.Handled = true;
        };

        ApplyCamera(saveLater: false);
    }

    private void BuildZoomBar()
    {
        ZoomBar.Children.Clear();
        ZoomBar.Children.Add(new PixelFrame { Fill = Pixel.Brush(0xF3E8CF), ShadowDepth = 2 });
        var segs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 2, 6, 6) };
        ZoomBar.Children.Add(segs);

        Button Seg(UIElement face, double width, string id, string name, Action click)
        {
            var b = new Button
            {
                Style = Ui.Style("BareBtn"),
                Padding = new Thickness(0),
                Width = width,
                Height = 28,
                Focusable = false,
                Background = Brushes.Transparent,
                Content = face,
                Cursor = Cursors.Hand,
            };
            b.MouseEnter += (_, _) => b.Background = Pixel.Brush(0xFFF1B8);
            b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
            b.Click += (_, _) => click();
            b.ToolTip = name;
            AutomationProperties.SetAutomationId(b, id);
            AutomationProperties.SetName(b, name);
            segs.Children.Add(b);
            return b;
        }

        void Divider(bool strong) => segs.Children.Add(new Border
        {
            Width = 2,
            Background = strong ? Pixel.Ink : Pixel.Brush(0xC9B994),
            Margin = strong ? new Thickness(0) : new Thickness(0, 5, 0, 5),
        });

        Seg(Ui.Text("−", Pixel.Ink, 18, wrap: false).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, -1, 0, 0); }),
            28, "BoardZoomOut", L.T("缩小画布"), () => ZoomAroundCenter(_zoom / 1.2));
        Divider(false);
        _zoomReadout = Ui.Text("100%", Pixel.Ink, 14, wrap: false);
        _zoomReadout.HorizontalAlignment = HorizontalAlignment.Center;
        _zoomReadout.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(_zoomReadout, "BoardZoomReadout");
        Seg(_zoomReadout, 52, "BoardZoomReset", L.T("回到 100% 与原点"), ResetCamera);
        Divider(false);
        Seg(Ui.Text("+", Pixel.Ink, 18, wrap: false).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, -1, 0, 0); }),
            28, "BoardZoomIn", L.T("放大画布"), () => ZoomAroundCenter(_zoom * 1.2));
        Divider(true);
        Seg(Ui.Text(L.T("全览"), Pixel.Ink, 14, wrap: false).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
            L.Pick(40, 40), "BoardZoomFit", L.T("居中显示全部内容"), FitAllNodes);
    }

    private void UpdateBackdropBrush(int materialIndex)
    {
        var bmp = Pixel.Material(materialIndex);
        // 不能冻结 brush：要实时修改 Transform 跟随视口平移缩放
        var brush = new ImageBrush(bmp)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, bmp.PixelWidth * Pixel.U, bmp.PixelHeight * Pixel.U),
            Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        _backdropTransform = new MatrixTransform(_zoom, 0, 0, _zoom, _camX, _camY);
        brush.Transform = _backdropTransform;
        _backdropBrush = brush;
        BoardBackdrop.Fill = brush;
    }

    // ---------- 坐标换算 ----------

    public Point ViewportToWorld(Point viewportPoint) =>
        new((viewportPoint.X - _camX) / _zoom, (viewportPoint.Y - _camY) / _zoom);

    public Point WorldToViewport(Point worldPoint) =>
        new(worldPoint.X * _zoom + _camX, worldPoint.Y * _zoom + _camY);

    private Point ViewCenterWorld()
    {
        double vw = BoardViewport.ActualWidth > 0 ? BoardViewport.ActualWidth : 900;
        double vh = BoardViewport.ActualHeight > 0 ? BoardViewport.ActualHeight : 600;
        return ViewportToWorld(new Point(vw / 2, vh / 2));
    }

    // ---------- 缩放与平移 ----------

    private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // 如果鼠标在某个需要滚动的输入框里（比如编辑长便签），让输入框自己滚
        if (e.OriginalSource is DependencyObject d && FindParent<TextBoxBase>(d) is not null) return;

        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            // Shift + 滚轮横向移动视角
            _camX += e.Delta * 0.8;
            ApplyCamera(saveLater: true);
            return;
        }

        double steps = e.Delta / 120.0;
        var cursor = e.GetPosition(BoardViewport);
        SetBoardZoom(_zoom * Math.Pow(1.12, steps), cursor);
    }

    private void OnViewportMouseDown(object sender, MouseButtonEventArgs e)
    {
        // 正在拉胶带或拉红线时，右键只用来取消拉线，不触发平移
        if (_pulling || _linking) return;
        if (e.ChangedButton is not (MouseButton.Right or MouseButton.Middle)) return;

        // 在输入框或菜单按钮里按右键，保留其原生行为（复制/粘贴等）
        if (e.ChangedButton == MouseButton.Right &&
            e.OriginalSource is DependencyObject d &&
            FindParent<TextBoxBase>(d) is not null)
            return;

        _suppressContextMenu = false;
        _panCandidate = true;
        _panning = false;
        _panButton = e.ChangedButton;
        _panStartScreen = e.GetPosition(BoardViewport);
        _panStartCamX = _camX;
        _panStartCamY = _camY;
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_panCandidate && !_panning) return;
        bool held = _panButton == MouseButton.Right
            ? e.RightButton == MouseButtonState.Pressed
            : e.MiddleButton == MouseButtonState.Pressed;
        if (!held)
        {
            EndPan();
            return;
        }

        var now = e.GetPosition(BoardViewport);
        double dx = now.X - _panStartScreen.X;
        double dy = now.Y - _panStartScreen.Y;
        if (!_panning)
        {
            double threshold = _panButton == MouseButton.Middle ? 2 : PanThreshold;
            if (Math.Abs(dx) + Math.Abs(dy) < threshold) return;
            _panning = true;
            _suppressContextMenu = _panButton == MouseButton.Right;
            BoardViewport.CaptureMouse();
            BoardViewport.Cursor = Cursors.SizeAll;
        }

        _camX = _panStartCamX + dx;
        _camY = _panStartCamY + dy;
        ApplyCamera(saveLater: true);
        e.Handled = true;
    }

    private void OnViewportMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != _panButton) return;
        bool wasPanning = _panning;
        EndPan();
        if (wasPanning)
        {
            // 吞掉拖动画布后的右键松开事件，并在本次事件派发完毕后自动复位标记，避免影响下次点击
            e.Handled = true;
            if (_suppressContextMenu)
                Dispatcher.BeginInvoke(() => _suppressContextMenu = false, DispatcherPriority.Input);
        }
    }

    private void EndPan()
    {
        bool hadCapture = _panning;
        _panCandidate = false;
        _panning = false;
        if (hadCapture)
        {
            BoardViewport.ReleaseMouseCapture();
            BoardViewport.Cursor = null;
        }
    }

    private void SetBoardZoom(double nextZoom, Point anchorInViewport)
    {
        nextZoom = Math.Clamp(nextZoom, MinBoardZoom, MaxBoardZoom);
        if (Math.Abs(nextZoom - _zoom) < 0.0005) return;

        var world = ViewportToWorld(anchorInViewport);
        _zoom = nextZoom;
        _camX = anchorInViewport.X - world.X * _zoom;
        _camY = anchorInViewport.Y - world.Y * _zoom;
        ApplyCamera(saveLater: true);
    }

    private void ZoomAroundCenter(double nextZoom)
    {
        double vw = BoardViewport.ActualWidth > 0 ? BoardViewport.ActualWidth : 900;
        double vh = BoardViewport.ActualHeight > 0 ? BoardViewport.ActualHeight : 600;
        SetBoardZoom(nextZoom, new Point(vw / 2, vh / 2));
    }

    private void ResetCamera()
    {
        _zoom = 1;
        _camX = 0;
        _camY = 0;
        ApplyCamera(saveLater: true);
    }

    /// <summary>缩放并平移视口，使当前板上全部元素正好居中显示在可见区域。</summary>
    private void FitAllNodes()
    {
        var items = BoardCanvas.Children.OfType<FrameworkElement>()
            .Where(el => el is NoteView or SheetView or ClipView or PhotoView)
            .ToList();
        if (items.Count == 0)
        {
            ResetCamera();
            return;
        }

        BoardCanvas.UpdateLayout();
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (var el in items)
        {
            double x = Canvas.GetLeft(el);
            double y = Canvas.GetTop(el);
            double w = el.ActualWidth > 0 ? el.ActualWidth : el.Width;
            double h = HeightOf(el);
            if (double.IsNaN(x) || double.IsNaN(y)) continue;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x + w);
            maxY = Math.Max(maxY, y + h);
        }
        if (minX == double.MaxValue) { ResetCamera(); return; }

        double vw = Math.Max(200, BoardViewport.ActualWidth);
        double vh = Math.Max(200, BoardViewport.ActualHeight);
        const double pad = 56;
        double contentW = Math.Max(1, maxX - minX);
        double contentH = Math.Max(1, maxY - minY);
        double fitZoom = Math.Clamp(Math.Min((vw - pad * 2) / contentW, (vh - pad * 2) / contentH), MinBoardZoom, 1.0);

        _zoom = fitZoom;
        double cx = (minX + maxX) / 2;
        double cy = (minY + maxY) / 2;
        _camX = vw / 2 - cx * _zoom;
        _camY = vh / 2 - cy * _zoom;
        ApplyCamera(saveLater: true);
    }

    private void CenterOnWorld(Point world, double? minZoom = null)
    {
        if (minZoom is { } mz && _zoom < mz) _zoom = Math.Clamp(mz, MinBoardZoom, MaxBoardZoom);
        double vw = BoardViewport.ActualWidth > 0 ? BoardViewport.ActualWidth : 900;
        double vh = BoardViewport.ActualHeight > 0 ? BoardViewport.ActualHeight : 600;
        _camX = vw / 2 - world.X * _zoom;
        _camY = vh / 2 - world.Y * _zoom;
        ApplyCamera(saveLater: true);
    }

    private void ApplyCamera(bool saveLater)
    {
        double tx = Math.Round(_camX);
        double ty = Math.Round(_camY);
        var matrix = new Matrix(_zoom, 0, 0, _zoom, tx, ty);
        BoardTransform.Matrix = matrix;
        LinkTransform.Matrix = matrix;
        if (_backdropTransform is not null) _backdropTransform.Matrix = matrix;
        if (_zoomReadout is not null) _zoomReadout.Text = $"{Math.Round(_zoom * 100)}%";

        if (saveLater)
        {
            _camDirty = true;
            _camSaveTimer.Stop();
            _camSaveTimer.Start();
        }
    }

    private void LoadCameraForCurrentBoard()
    {
        _camSaveTimer.Stop();
        _camDirty = false;
        if (Data.Camera is { } cam)
        {
            _zoom = Math.Clamp(double.IsFinite(cam.Zoom) ? cam.Zoom : 1, MinBoardZoom, MaxBoardZoom);
            _camX = double.IsFinite(cam.X) ? cam.X : 0;
            _camY = double.IsFinite(cam.Y) ? cam.Y : 0;
        }
        else
        {
            _zoom = 1;
            _camX = 0;
            _camY = 0;
        }
        ApplyCamera(saveLater: false);
    }

    private void FlushCameraSave()
    {
        _camSaveTimer.Stop();
        if (!_camDirty) return;
        _camDirty = false;

        bool isDefault = Math.Abs(_camX) < 0.5 && Math.Abs(_camY) < 0.5 && Math.Abs(_zoom - 1) < 0.005;
        if (isDefault)
        {
            if (Data.Camera is null) return;
            Data.Camera = null;
        }
        else
        {
            Data.Camera = new BoardCamera
            {
                X = Math.Round(_camX, 1),
                Y = Math.Round(_camY, 1),
                Zoom = Math.Round(_zoom, 3),
            };
        }
        Save();
    }
}

internal static class ElementExt
{
    public static T Also<T>(this T obj, Action<T> init)
    {
        init(obj);
        return obj;
    }
}
