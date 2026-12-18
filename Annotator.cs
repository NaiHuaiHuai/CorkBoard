using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CorkBoard;

public enum MarkKind { Circle, Box, Arrow }

/// <summary>一个标记，坐标是“格子”（标记层的像素），不是原图像素。</summary>
public sealed record Mark(MarkKind Kind, Color Color, Point From, Point To);

/// <summary>
/// 在截图上画像素风的圈、框、箭头。标记先画在一张低分辨率的图层上（一格 = 原图的几个像素），
/// 不做抗锯齿，再按最近邻放大盖到原图上，所以线条是一格一格的像素块，和软件的风格一致。
/// 预览和保存用的是同一张图层，看到什么就存什么。
/// </summary>
public sealed class Annotator
{
    public static readonly Color Red = Color.FromRgb(0xE0, 0x45, 0x3A);
    public static readonly Color Yellow = Color.FromRgb(0xF7, 0xD1, 0x54);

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
        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
        using (var dc = visual.RenderOpen())
        {
            foreach (var mark in pending is null ? Marks : Marks.Append(pending)) Draw(dc, mark);
        }
        var layer = new RenderTargetBitmap(Columns, Rows, 96, 96, PixelFormats.Pbgra32);
        layer.Render(visual);
        layer.Freeze();
        return layer;
    }

    private static void Draw(DrawingContext dc, Mark mark)
    {
        // 先画深色描边再画彩色，放在浅色或深色背景上都看得清
        var dark = mark.Color == Yellow ? Color.FromRgb(0x2B, 0x1B, 0x10) : Color.FromRgb(0x5A, 0x14, 0x10);
        foreach (var (color, width) in new[] { (dark, 4.0), (mark.Color, 2.0) })
        {
            var pen = new Pen(new SolidColorBrush(color), width) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square, LineJoin = PenLineJoin.Miter };
            pen.Freeze();
            var rect = new Rect(mark.From, mark.To);
            switch (mark.Kind)
            {
                case MarkKind.Circle:
                    dc.DrawEllipse(null, pen, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), Math.Max(1, rect.Width / 2), Math.Max(1, rect.Height / 2));
                    break;
                case MarkKind.Box:
                    dc.DrawRectangle(null, pen, rect);
                    break;
                case MarkKind.Arrow:
                    dc.DrawLine(pen, mark.From, mark.To);
                    var dir = mark.To - mark.From;
                    if (dir.Length < 0.5) break;
                    dir.Normalize();
                    double head = Math.Clamp((mark.To - mark.From).Length * 0.35, 3, 7);
                    foreach (double angle in new[] { 150.0, -150.0 })
                    {
                        double r = angle * Math.PI / 180;
                        var wing = new Vector(dir.X * Math.Cos(r) - dir.Y * Math.Sin(r), dir.X * Math.Sin(r) + dir.Y * Math.Cos(r));
                        dc.DrawLine(pen, mark.To, mark.To + wing * head);
                    }
                    break;
            }
        }
    }

    /// <summary>原图 + 放大后的标记层，原图分辨率。</summary>
    public BitmapSource Compose()
    {
        int w = _source.PixelWidth, h = _source.PixelHeight;
        var layer = Render();
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(_source, new Rect(0, 0, w, h));
            dc.DrawImage(layer, new Rect(0, 0, Columns * Cell, Rows * Cell));
        }
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }
}
