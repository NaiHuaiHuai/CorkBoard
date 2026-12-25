using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CorkBoard;

/// <summary>所有可以通过图钉/夹子互相缠线的节点视图统一实现此接口。</summary>
public interface ILinkableNode
{
    string NodeId { get; }
    string NodeKind { get; }
    FrameworkElement PinHandle { get; }
    Point PinAnchorIn(Canvas canvas);
    void SetLinkHighlight(bool target, bool inChain);
}

/// <summary>计算自然下垂的侦探软木板红线/ComfyUI 曲线采样点。</summary>
public static class LinkGeometry
{
    /// <summary>计算二次贝塞尔曲线的控制点：水平拉开时自然下垂，纯竖直时微微侧弯避免重合。</summary>
    public static Point ControlPoint(Point a, Point b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double midX = (a.X + b.X) / 2;
        double midY = (a.Y + b.Y) / 2;

        // 水平连线自然受重力下垂；距离极近时保留最小垂度
        double sag = Math.Clamp(dist * 0.18, 16, 110);
        if (Math.Abs(dx) < 36 && Math.Abs(dy) > 48)
        {
            // 上下垂直排列时略微向右弓出，方便看清多根线
            double bow = Math.Clamp(Math.Abs(dy) * 0.14, 18, 64);
            return new Point(midX + bow, midY);
        }
        return new Point(midX, midY + sag);
    }

    public static Point Eval(Point a, Point c, Point b, double t)
    {
        double u = 1 - t;
        return new Point(
            u * u * a.X + 2 * u * t * c.X + t * t * b.X,
            u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y);
    }

    public static Vector Tangent(Point a, Point c, Point b, double t) => new(
        2 * (1 - t) * (c.X - a.X) + 2 * t * (b.X - c.X),
        2 * (1 - t) * (c.Y - a.Y) + 2 * t * (b.Y - c.Y));

    /// <summary>按像素格密度采样曲线点，保证任何长度下都是连贯的像素阶梯线。</summary>
    public static List<Point> Sample(Point a, Point c, Point b)
    {
        double est = (c - a).Length + (b - c).Length;
        int steps = Math.Clamp((int)(est / Pixel.U), 12, 1400);
        var pts = new List<Point>(steps + 1);
        Point last = new(double.NaN, double.NaN);
        for (int i = 0; i <= steps; i++)
        {
            var raw = Eval(a, c, b, (double)i / steps);
            var snapped = new Point(Ui.Snap(raw.X), Ui.Snap(raw.Y));
            if (snapped != last)
            {
                pts.Add(snapped);
                last = snapped;
            }
        }
        return pts;
    }

    /// <summary>计算图钉图标在世界画布中的中心锚点（绕线位置）。</summary>
    public static Point PinCenter(FrameworkElement pin, Canvas canvas)
    {
        double w = pin.ActualWidth > 0 ? pin.ActualWidth : pin.Width;
        double h = pin.ActualHeight > 0 ? pin.ActualHeight : pin.Height;
        if (double.IsNaN(w) || w <= 0) w = 18;
        if (double.IsNaN(h) || h <= 0) h = 16;
        // 锚点取钉帽中下部，像棉线绕在图钉针脖上
        var local = new Point(w / 2, h * 0.45);
        try
        {
            return pin.TranslatePoint(local, canvas);
        }
        catch (InvalidOperationException)
        {
            return new Point(0, 0);
        }
    }
}

/// <summary>像素风红线本体绘制器（负责硬边方块、阴影、两端线结与方向箭头）。</summary>
internal sealed class ThreadVisual : FrameworkElement
{
    private Point _from;
    private Point _to;
    private string _colorKey = "red";
    private bool _directed = true;
    private bool _active;
    private bool _dimmed;

    public ThreadVisual()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    public void Update(Point from, Point to, string colorKey, bool directed, bool active, bool dimmed)
    {
        _from = from;
        _to = to;
        _colorKey = colorKey;
        _directed = directed;
        _active = active;
        _dimmed = dimmed;
        Opacity = dimmed ? 0.28 : 1;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if ((_to - _from).Length < 2) return;
        int u = Pixel.U;
        int size = _active ? u * 2 : u * 3 / 2; // 平时 3px 细韧棉线，高亮时 4px
        if (size < u) size = u;
        double half = size / 2.0;

        var palette = BoardGraph.ColorOf(_colorKey);
        var lineBrush = new SolidColorBrush(_active ? palette.Highlight : palette.Line);
        var coreBrush = new SolidColorBrush(palette.Line);
        var shadowBrush = new SolidColorBrush(palette.Shadow);
        lineBrush.Freeze();
        coreBrush.Freeze();
        shadowBrush.Freeze();

        var ctrl = LinkGeometry.ControlPoint(_from, _to);
        var pts = LinkGeometry.Sample(_from, ctrl, _to);

        // 1. 硬阴影（向右下偏 1 格，增强立体悬浮感）
        foreach (var p in pts)
            dc.DrawRectangle(shadowBrush, null, new Rect(p.X - half + u, p.Y - half + u, size, size));

        // 2. 主棉线
        foreach (var p in pts)
            dc.DrawRectangle(lineBrush, null, new Rect(p.X - half, p.Y - half, size, size));

        // 3. 高亮时在中心多压一格原色保持锐利辨识度
        if (_active)
        {
            foreach (var p in pts)
                dc.DrawRectangle(coreBrush, null, new Rect(p.X - u / 2.0, p.Y - u / 2.0, u, u));
        }

        // 4. 两端绕在图钉上的像素线结小圈
        DrawKnot(dc, _from, lineBrush, coreBrush, shadowBrush, u);
        DrawKnot(dc, _to, lineBrush, coreBrush, shadowBrush, u);

        // 5. 方向小箭头（画在中点偏向终点的位置，表达思维链流向）
        if (_directed)
        {
            var arrowAt = LinkGeometry.Eval(_from, ctrl, _to, 0.56);
            var tangent = LinkGeometry.Tangent(_from, ctrl, _to, 0.56);
            if (tangent.Length > 0.01)
            {
                tangent.Normalize();
                var perp = new Vector(-tangent.Y, tangent.X);
                double len = _active ? 14 : 11;
                double spread = _active ? 8 : 6.5;
                var wing1 = arrowAt - tangent * len + perp * spread;
                var wing2 = arrowAt - tangent * len - perp * spread;
                DrawPixelSegment(dc, wing1, arrowAt, shadowBrush, size, new Vector(u, u));
                DrawPixelSegment(dc, wing2, arrowAt, shadowBrush, size, new Vector(u, u));
                DrawPixelSegment(dc, wing1, arrowAt, _active ? coreBrush : lineBrush, size, new Vector(0, 0));
                DrawPixelSegment(dc, wing2, arrowAt, _active ? coreBrush : lineBrush, size, new Vector(0, 0));
            }
        }
    }

    private static void DrawKnot(DrawingContext dc, Point center, Brush main, Brush dark, Brush shadow, int u)
    {
        double x = Ui.Snap(center.X), y = Ui.Snap(center.Y);
        dc.DrawRectangle(shadow, null, new Rect(x - 3 + u, y - 3 + u, 6, 6));
        dc.DrawRectangle(dark, null, new Rect(x - 4, y - 4, 8, 8));
        dc.DrawRectangle(main, null, new Rect(x - 2, y - 2, 4, 4));
    }

    private static void DrawPixelSegment(DrawingContext dc, Point a, Point b, Brush brush, int size, Vector offset)
    {
        var delta = b - a;
        int steps = Math.Max(1, (int)(delta.Length / Pixel.U));
        double half = size / 2.0;
        for (int i = 0; i <= steps; i++)
        {
            var p = a + delta * ((double)i / steps);
            dc.DrawRectangle(brush, null, new Rect(Ui.Snap(p.X + offset.X) - half, Ui.Snap(p.Y + offset.Y) - half, size, size));
        }
    }
}

/// <summary>一条已钉好的连线视图：像素棉线 + 透明宽命中条 + 可选的像素风关系标签纸条。</summary>
public sealed class LinkView : Canvas
{
    public BoardLink Model { get; }

    private readonly ThreadVisual _visual = new();
    private readonly Path _hitPath;
    private readonly Grid _labelBadge;
    private readonly TextBlock _labelText;
    private Point _from;
    private Point _to;
    private bool _active;
    private bool _dimmed;

    public event Action<LinkView>? HoverChanged;
    public event Action<LinkView>? DoubleClicked;
    public event Action<LinkView, ContextMenu>? MenuOpening;

    public bool IsHovered { get; private set; }

    public LinkView(BoardLink model)
    {
        Model = model;
        Background = null;
        Children.Add(_visual);

        // 隐形宽命中条，方便点击、双击和右键细棉线
        _hitPath = new Path
        {
            Stroke = Brushes.Transparent,
            StrokeThickness = 16,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Cursor = Cursors.Hand,
            IsHitTestVisible = true,
        };
        Children.Add(_hitPath);

        // 关系小纸条标签
        _labelBadge = new Grid
        {
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed,
        };
        _labelBadge.Children.Add(new PixelFrame { Fill = Pixel.Brush(0xFFF6DC), ShadowDepth = 1 });
        _labelText = Ui.Text("", Pixel.Ink, 12, wrap: false);
        _labelText.Margin = new Thickness(7, 2, 9, 4);
        _labelBadge.Children.Add(_labelText);
        AutomationProperties.SetAutomationId(_labelBadge, $"LinkLabel_{model.Id}");
        Children.Add(_labelBadge);

        var menu = new ContextMenu { Style = Ui.Style("PixelMenu") };
        menu.Opened += (_, _) => MenuOpening?.Invoke(this, menu);
        _hitPath.ContextMenu = menu;
        _labelBadge.ContextMenu = menu;

        void Enter()
        {
            IsHovered = true;
            HoverChanged?.Invoke(this);
        }
        void Leave()
        {
            IsHovered = false;
            HoverChanged?.Invoke(this);
        }
        void Click(object? s, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                e.Handled = true;
                DoubleClicked?.Invoke(this);
            }
        }

        _hitPath.MouseEnter += (_, _) => Enter();
        _hitPath.MouseLeave += (_, _) => Leave();
        _hitPath.MouseLeftButtonDown += Click;
        _labelBadge.MouseEnter += (_, _) => Enter();
        _labelBadge.MouseLeave += (_, _) => Leave();
        _labelBadge.MouseLeftButtonDown += Click;

        RefreshLabel();
    }

    public void RefreshLabel()
    {
        string text = Model.Label?.Trim() ?? "";
        _labelText.Text = text;
        _labelBadge.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _hitPath.ToolTip = text.Length > 0 ? L.T($"{text}（双击改名 · 右键菜单）") : L.T("双击写关系标签 · 右键换色/删线");
        _labelBadge.ToolTip = _hitPath.ToolTip;
        PositionLabel();
    }

    public void SetEndpoints(Point from, Point to)
    {
        _from = from;
        _to = to;
        var ctrl = LinkGeometry.ControlPoint(from, to);

        // 命中条两端各退让约 16px，把图钉帽子完全留给 PinHandle，
        // 这样同一枚图钉即使连着多根线也能随时再拖出新分支
        double totalLen = (to - from).Length;
        var geo = new PathGeometry();
        if (totalLen > 40)
        {
            double padT = Math.Clamp(16.0 / totalLen, 0.04, 0.28);
            var segPts = new List<Point>();
            const int slices = 16;
            for (int i = 0; i <= slices; i++)
            {
                double t = padT + (1 - 2 * padT) * i / slices;
                segPts.Add(LinkGeometry.Eval(from, ctrl, to, t));
            }
            var fig = new PathFigure { StartPoint = segPts[0], IsClosed = false, IsFilled = false };
            for (int i = 1; i < segPts.Count; i++)
                fig.Segments.Add(new LineSegment(segPts[i], isStroked: true));
            geo.Figures.Add(fig);
        }
        geo.Freeze();
        _hitPath.Data = geo;

        Redraw();
        PositionLabel();
    }

    public void SetHighlight(bool active, bool dimmed)
    {
        _active = active;
        _dimmed = dimmed;
        _labelBadge.Opacity = dimmed ? 0.35 : 1;
        Redraw();
    }

    private void Redraw() =>
        _visual.Update(_from, _to, Model.Color, Model.Directed, _active || IsHovered, _dimmed && !IsHovered);

    private void PositionLabel()
    {
        if (_labelBadge.Visibility != Visibility.Visible) return;
        var ctrl = LinkGeometry.ControlPoint(_from, _to);
        var mid = LinkGeometry.Eval(_from, ctrl, _to, 0.5);
        _labelBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = _labelBadge.DesiredSize.Width;
        double h = _labelBadge.DesiredSize.Height;
        Canvas.SetLeft(_labelBadge, Ui.Snap(mid.X - w / 2));
        Canvas.SetTop(_labelBadge, Ui.Snap(mid.Y - h - 8));
    }
}

/// <summary>正在从图钉拖出、还没松手的临时红线。</summary>
public sealed class LinkDraftView : FrameworkElement
{
    private Point _from;
    private Point _to;
    private bool _snapped;

    public LinkDraftView()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    public void Update(Point from, Point to, bool snapped)
    {
        _from = from;
        _to = to;
        _snapped = snapped;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if ((_to - _from).Length < 2) return;
        int u = Pixel.U;
        var palette = BoardGraph.ColorOf("red");
        var brush = new SolidColorBrush(_snapped ? palette.Highlight : palette.Line);
        var shadow = new SolidColorBrush(palette.Shadow);
        brush.Freeze();
        shadow.Freeze();

        var ctrl = LinkGeometry.ControlPoint(_from, _to);
        var pts = LinkGeometry.Sample(_from, ctrl, _to);
        int size = _snapped ? u * 2 : u;
        double half = size / 2.0;

        for (int i = 0; i < pts.Count; i++)
        {
            // 未磁吸时隔一格虚线提示预览，吸附到目标图钉后变成实线
            if (!_snapped && (i / 3) % 2 == 1) continue;
            var p = pts[i];
            dc.DrawRectangle(shadow, null, new Rect(p.X - half + u, p.Y - half + u, size, size));
            dc.DrawRectangle(brush, null, new Rect(p.X - half, p.Y - half, size, size));
        }

        // 终点准星小环
        double tx = Ui.Snap(_to.X), ty = Ui.Snap(_to.Y);
        int r = _snapped ? 8 : 5;
        dc.DrawRectangle(brush, null, new Rect(tx - r, ty - r, r * 2, 2));
        dc.DrawRectangle(brush, null, new Rect(tx - r, ty + r - 2, r * 2, 2));
        dc.DrawRectangle(brush, null, new Rect(tx - r, ty - r, 2, r * 2));
        dc.DrawRectangle(brush, null, new Rect(tx + r - 2, ty - r, 2, r * 2));
    }
}
