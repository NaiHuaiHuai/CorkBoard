using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CorkBoard;

/// <summary>板上的夹子：一叠纸加一个长尾夹。点一下翻看，拖便签上来就夹住，按住长尾夹拖线连接。</summary>
public sealed class ClipView : Grid, ILinkableNode
{
    public const double ViewWidth = 188;
    private const double SpriteHeight = 24;

    public Clip Model { get; }

    public string NodeId => Model.Id;
    public string NodeKind => "clip";
    public FrameworkElement PinHandle => _sprite;

    private readonly PixelFrame _top;
    private readonly Image _sprite;

    public static readonly Brush PhotoPaper = Pixel.Brush(0xFAF6EC);

    public ClipView(Clip clip, Func<string, string>? imagePath = null)
    {
        Model = clip;
        Width = ViewWidth;
        Height = 204;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, L.T($"夹子：{clip.Title}"));

        // 后面露出的纸边，张数越多越厚
        int layers = Math.Min(2, Math.Max(0, clip.Notes.Count - 1));
        for (int i = layers; i >= 1; i--)
        {
            Children.Add(new PixelFrame
            {
                Fill = PageFill(clip.Notes[i]),
                ShadowDepth = i == layers ? 2 : 0,
                Margin = new Thickness(i * 6, 12 + i * 6, 0, 0),
            });
        }

        var first = clip.Notes.FirstOrDefault();
        _top = new PixelFrame
        {
            Fill = first is null ? Pixel.Paper : PageFill(first),
            ShadowDepth = layers == 0 ? 2 : 0,
            Speckle = true,
            Margin = new Thickness(0, 12, 12, 12),
        };
        Children.Add(_top);

        var body = new DockPanel { Margin = new Thickness(14, 34, 28, 22), LastChildFill = true };
        var title = Ui.Text(clip.Title, wrap: false);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        DockPanel.SetDock(title, Dock.Top);
        body.Children.Add(title);

        var count = Ui.Text(clip.Notes.Count == 0 ? L.T("把便签拖到这里") : L.T($"共 {clip.Notes.Count} 张"), Pixel.Muted, wrap: false);
        DockPanel.SetDock(count, Dock.Bottom);
        body.Children.Add(count);

        if (first?.Image is { } file && imagePath is not null)
        {
            // 第一页是图片：露出一张小缩略图
            var thumb = new Image
            {
                Source = PhotoStore.Load(imagePath(file), 320),
                // 按纸面宽度铺满，长截图只露出顶上一截
                Stretch = Stretch.Uniform,
                Width = ViewWidth - 14 - 28,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };
            // 高度按比例算好，否则会被纸面高度限制而缩成细条
            if (thumb.Source is System.Windows.Media.Imaging.BitmapSource { PixelWidth: > 0 } src) { thumb.Stretch = Stretch.Fill; thumb.Height = thumb.Width * src.PixelHeight / src.PixelWidth; }
            RenderOptions.SetBitmapScalingMode(thumb, BitmapScalingMode.HighQuality);
            body.Children.Add(new Border { Child = thumb, ClipToBounds = true, Margin = new Thickness(0, 6, 0, 4), BorderBrush = Pixel.Brush(0xD8CFC0), BorderThickness = new Thickness(1) });
        }
        else if (first is not null)
        {
            var preview = Ui.Text(first.Text.ReplaceLineEndings(" "), Pixel.Muted);
            preview.TextTrimming = TextTrimming.CharacterEllipsis;
            preview.Margin = new Thickness(0, 4, 0, 4);
            body.Children.Add(preview);
        }
        Children.Add(body);

        _sprite = Ui.Sprite(Pixel.ClipSprite(clip.Color));
        _sprite.HorizontalAlignment = HorizontalAlignment.Center;
        _sprite.VerticalAlignment = VerticalAlignment.Top;
        _sprite.Margin = new Thickness(0, 0, 12, 0);
        _sprite.RenderTransform = new TranslateTransform();
        Children.Add(_sprite);
    }

    /// <summary>图片页用相纸的米白色，普通便签用它自己的颜色。</summary>
    public static Brush PageFill(Note note) => note.Image is not null ? PhotoPaper : Pixel.NoteColors[Math.Clamp(note.Color, 0, Pixel.NoteColors.Length - 1)];

    /// <summary>便签拖到上方时：纸变亮，夹子抬起来，表示松手就夹住。</summary>
    public void SetDropTarget(bool active)
    {
        _top.Lighten = active;
        ((TranslateTransform)_sprite.RenderTransform).Y = active ? -SpriteHeight / 3 : 0;
    }

    public Point PinAnchorIn(Canvas canvas) => LinkGeometry.PinCenter(_sprite, canvas);

    public void SetLinkHighlight(bool target, bool inChain)
    {
        _top.Lighten = target || inChain;
        _top.Outline = target ? Pixel.Brush(0xC83E32) : inChain ? Pixel.Brush(0xE8A84A) : Pixel.Ink;
        ((TranslateTransform)_sprite.RenderTransform).Y = target ? -4 : 0;
    }
}
