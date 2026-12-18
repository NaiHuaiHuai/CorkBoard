using System.Windows;
using System.Windows.Media;

namespace CorkBoard;

/// <summary>
/// 粘在两张清单接缝上的一小段透明胶带。两端是锯齿（被切割器切开的样子），
/// 半透明，能隐约看到下面的纸。
/// </summary>
public sealed class TapeView : FrameworkElement
{
    public const double Long = 72, Short = 24;

    public Tape Model { get; }

    public static readonly DependencyProperty HorizontalProperty = DependencyProperty.Register(
        nameof(Horizontal), typeof(bool), typeof(TapeView), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>true 表示胶带横着贴（两张清单左右相邻）。</summary>
    public bool Horizontal { get => (bool)GetValue(HorizontalProperty); set => SetValue(HorizontalProperty, value); }

    private static readonly Brush Body = Frozen(Color.FromArgb(0xA8, 0xC8, 0xE6, 0xF4));
    private static readonly Brush Edge = Frozen(Color.FromArgb(0xD8, 0x8F, 0xC4, 0xDC));
    private static readonly Brush Shine = Frozen(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF));

    public TapeView(Tape model)
    {
        Model = model;
        SnapsToDevicePixels = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        int u = Pixel.U;
        // 统一按“横着”的方向画，竖着的时候把坐标对调
        int length = (int)((Horizontal ? ActualWidth : ActualHeight) / u);
        int thick = (int)((Horizontal ? ActualHeight : ActualWidth) / u);
        if (length < 4 || thick < 3) return;

        void Block(int along, int across, int len, int th, Brush b)
        {
            if (len <= 0 || th <= 0) return;
            var r = Horizontal
                ? new Rect(along * u, across * u, len * u, th * u)
                : new Rect(across * u, along * u, th * u, len * u);
            dc.DrawRectangle(b, null, r);
        }

        for (int row = 0; row < thick; row++)
        {
            // 每行两端错开一格，形成锯齿
            int cut = row % 2 == 0 ? 0 : 1;
            bool edge = row == 0 || row == thick - 1;
            Block(cut, row, length - cut * 2, 1, edge ? Edge : Body);
        }
        Block(2, 1, length - 4, 1, Shine);
    }
}

/// <summary>从胶带座里被拉出来的长胶带。逐格盖印方块，画出来的斜线也是像素风的阶梯。</summary>
public sealed class TapeStrip : FrameworkElement
{
    private Point _from, _to;

    private static readonly Brush EdgeBrush = Frozen(Color.FromRgb(0x8C, 0xC4, 0xDC));
    private static readonly Brush BodyBrush = Frozen(Color.FromRgb(0xD4, 0xEE, 0xF8));

    public TapeStrip()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        // 整条一起半透明：方块之间的重叠不会叠出深浅
        Opacity = 0.78;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public Point From { get => _from; set { _from = value; InvalidateVisual(); } }
    public Point To { get => _to; set { _to = value; InvalidateVisual(); } }

    protected override void OnRender(DrawingContext dc)
    {
        var delta = _to - _from;
        int steps = Math.Max(1, (int)(delta.Length / Pixel.U));
        var centers = new List<Point>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            var p = _from + delta * ((double)i / steps);
            centers.Add(new Point(Ui.Snap(p.X), Ui.Snap(p.Y)));
        }
        foreach (var c in centers) dc.DrawRectangle(EdgeBrush, null, new Rect(c.X - 8, c.Y - 8, 16, 16));
        foreach (var c in centers) dc.DrawRectangle(BodyBrush, null, new Rect(c.X - 6, c.Y - 6, 12, 12));
    }
}
