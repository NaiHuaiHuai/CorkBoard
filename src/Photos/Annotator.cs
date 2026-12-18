using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CorkBoard;

public enum MarkKind { Circle, Box, Arrow }

/// <summary>一个标记，坐标是“格子”（标记层的像素），不是原图像素。</summary>
/// <summary>Width 是笔画粗细（格子数），描边比它粗 2 格。</summary>
public sealed record Mark(MarkKind Kind, Color Color, Point From, Point To, int Width = 2);

/// <summary>
/// 在截图上画像素风的圈、框、箭头。标记先画在一张低分辨率的图层上（一格 = 原图的几个像素），
/// 不做抗锯齿，再按最近邻放大盖到原图上，所以线条是一格一格的像素块，和软件的风格一致。
/// 预览和保存用的是同一张图层，看到什么就存什么。
/// </summary>
public sealed class Annotator
{
    public static readonly Color Red = Color.FromRgb(0xE0, 0x45, 0x3A);
    public static readonly Color Yellow = Color.FromRgb(0xF7, 0xD1, 0x54);

    /// <summary>可选的颜色（按钮上的顺序）。</summary>
    public static readonly (Color Color, string Name)[] Palette =
    {
        (Red, L.T("红")),
        (Color.FromRgb(0xF0, 0x8A, 0x24), L.T("橙")),
        (Yellow, L.T("黄")),
        (Color.FromRgb(0x4C, 0xB0, 0x50), L.T("绿")),
        (Color.FromRgb(0x3D, 0x8F, 0xE0), L.T("蓝")),
        (Color.FromRgb(0x9B, 0x5D, 0xE5), L.T("紫")),
        (Color.FromRgb(0x24, 0x24, 0x28), L.T("黑")),
        (Color.FromRgb(0xF8, 0xF8, 0xF8), L.T("白")),
    };

    /// <summary>可选的笔画粗细（格子数）和名字。</summary>
    public static readonly (int Width, string Name)[] Widths = { (1, L.T("细")), (2, L.T("中")), (3, L.T("粗")), (5, L.T("特粗")) };

    /// <summary>描边色：深色的笔配浅描边，其余配同色系的深描边，放在什么底色上都看得清。</summary>
    public static Color OutlineOf(Color c)
    {
        double light = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        if (light < 0.25) return Color.FromRgb(0xF0, 0xF0, 0xF0);
        if (light > 0.9) return Color.FromRgb(0x3A, 0x3A, 0x40);
        return Color.FromRgb((byte)(c.R * 0.4), (byte)(c.G * 0.4), (byte)(c.B * 0.4));
    }

    public int Cell { get; }
    public int Columns { get; }
    public int Rows { get; }
    public List<Mark> Marks { get; } = new();

    private readonly BitmapSource _source;

    public Annotator(BitmapSource source)
    {
        _source = source;
        // 图越大，一格越大：线条在原图上的粗细跟着图的大小走
        Cell = Math.Max(2, (int)Math.Round(Math.Sqrt((double)source.PixelWidth * source.PixelHeight) / 280));
        Columns = (int)Math.Ceiling((double)source.PixelWidth / Cell);
        Rows = (int)Math.Ceiling((double)source.PixelHeight / Cell);
    }

    /// <summary>画出标记图层（加上正在拖的那一个）。</summary>
    public BitmapSource Render(Mark? pending = null)
    {
        // 每一笔的描边和彩色分开画、各自“二值化”（盖住一半以上的格子才算），再一层层叠上去：
        // WPF 画图总会留下半透明的边，不这样处理的话细线会糊成暗红色，边缘也会混出中间色
        var acc = new uint[Columns * Rows];
        var px = new uint[Columns * Rows];
        foreach (var mark in pending is null ? Marks : Marks.Append(pending))
        {
            double w = Math.Max(1, mark.Width);
            foreach (var (color, width) in new[] { (OutlineOf(mark.Color), w + 2), (mark.Color, w) })
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) DrawShape(dc, mark, width);
                var pass = new RenderTargetBitmap(Columns, Rows, 96, 96, PixelFormats.Pbgra32);
                pass.Render(visual);
                pass.CopyPixels(px, Columns * 4, 0);
                uint solid = 0xFF000000u | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
                for (int i = 0; i < px.Length; i++)
                    if ((px[i] >> 24) >= 128) acc[i] = solid;
            }
        }
        var layer = BitmapSource.Create(Columns, Rows, 96, 96, PixelFormats.Pbgra32, null, acc, Columns * 4);
        layer.Freeze();
        return layer;
    }

    /// <summary>按格子画一个形状（用不透明的白笔，只用来判断盖住了哪些格子）。点都放在格子正中。</summary>
    private static void DrawShape(DrawingContext dc, Mark mark, double width)
    {
        var pen = new Pen(Brushes.White, width) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square, LineJoin = PenLineJoin.Miter };
        pen.Freeze();
        var half = new Vector(0.5, 0.5);
        Point from = mark.From + half, to = mark.To + half;
        var rect = new Rect(from, to);
        double w = Math.Max(1, mark.Width);
        switch (mark.Kind)
        {
            case MarkKind.Circle:
                dc.DrawEllipse(null, pen, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), Math.Max(1, rect.Width / 2), Math.Max(1, rect.Height / 2));
                break;
            case MarkKind.Box:
                dc.DrawRectangle(null, pen, rect);
                break;
            case MarkKind.Arrow:
                dc.DrawLine(pen, from, to);
                var dir = to - from;
                if (dir.Length < 0.5) break;
                dir.Normalize();
                // 箭头头部跟着笔画粗细变大
                double head = Math.Clamp((to - from).Length * 0.35, 3 + w, 6 + w * 2);
                foreach (double angle in new[] { 150.0, -150.0 })
                {
                    double r = angle * Math.PI / 180;
                    var wing = new Vector(dir.X * Math.Cos(r) - dir.Y * Math.Sin(r), dir.X * Math.Sin(r) + dir.Y * Math.Cos(r));
                    dc.DrawLine(pen, to, to + wing * head);
                }
                break;
        }
    }

    /// <summary>原图 + 放大后的标记层，原图分辨率。</summary>
    public BitmapSource Compose()
    {
        int w = _source.PixelWidth, h = _source.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(_source, new Rect(0, 0, w, h));
            // 标记层先自己按格子放大（每格复制成 Cell×Cell 个像素），再 1:1 叠上去：
            // 交给绘图去放大会被平滑插值，像素块边缘就糊了
            dc.DrawImage(ScaleUp(Render(), Cell, w, h), new Rect(0, 0, w, h));
        }
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }

    /// <summary>最近邻放大到原图大小（多出原图的部分裁掉）。</summary>
    private static BitmapSource ScaleUp(BitmapSource layer, int cell, int width, int height)
    {
        int lw = layer.PixelWidth, lh = layer.PixelHeight;
        var src = new uint[lw * lh];
        layer.CopyPixels(src, lw * 4, 0);
        var dst = new uint[width * height];
        for (int y = 0; y < height; y++)
        {
            int sy = Math.Min(lh - 1, y / cell);
            for (int x = 0; x < width; x++)
                dst[y * width + x] = src[sy * lw + Math.Min(lw - 1, x / cell)];
        }
        var big = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, dst, width * 4);
        big.Freeze();
        return big;
    }
}
