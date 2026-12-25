using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CorkBoard;

/// <summary>图片文件的导入和清理。图片都复制进数据目录的 images 文件夹，原文件之后怎么变都不影响。</summary>
public static class PhotoStore
{
    public const long MaxBytes = 20L * 1024 * 1024;
    public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

    public static string Folder(string dataDir) => Path.Combine(dataDir, "images");

    /// <summary>当前的数据目录（Store 创建时设好），给不方便拿到 Store 的窗口用。</summary>
    public static string DataDir { get; set; } = "";
    public static string PathOf(string dataDir, Photo photo) => PathOf(dataDir, photo.File);
    public static string PathOf(string dataDir, string file) => Path.Combine(Folder(dataDir), file);

    public static bool LooksLikeImage(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>复制一个图片文件进来。读不了或太大时返回 null，并给出原因。</summary>
    public static string? ImportFile(string dataDir, string path, out string? problem)
    {
        problem = null;
        try
        {
            var info = new FileInfo(path);
            if (!LooksLikeImage(path)) { problem = L.T("不是支持的图片格式"); return null; }
            if (info.Length > MaxBytes) { problem = L.T("超过 20MB"); return null; }
            // 先试着解码，确认真的是张图
            using (var stream = File.OpenRead(path))
                _ = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;

            Directory.CreateDirectory(Folder(dataDir));
            string name = NewId.Make() + info.Extension.ToLowerInvariant();
            File.Copy(path, Path.Combine(Folder(dataDir), name));
            return name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            problem = L.T("读不了这张图片");
            return null;
        }
    }

    /// <summary>剪贴板里的 PNG 数据原样存下（浏览器复制的图片通常是这种，透明背景能保留）。</summary>
    public static string? ImportPngBytes(string dataDir, byte[] bytes)
    {
        try
        {
            using (var check = new MemoryStream(bytes))
                _ = BitmapDecoder.Create(check, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
            Directory.CreateDirectory(Folder(dataDir));
            string name = NewId.Make() + ".png";
            File.WriteAllBytes(Path.Combine(Folder(dataDir), name), bytes);
            return name;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>截图工具放进剪贴板的位图：存成 PNG。</summary>
    public static string ImportBitmap(string dataDir, BitmapSource bitmap)
    {
        // 截图的位图常常带着全为 0 的透明通道，直接存会变成全透明或黑底，这种情况按不透明处理
        if (bitmap.Format == PixelFormats.Bgra32 || bitmap.Format == PixelFormats.Pbgra32)
        {
            if (AlphaAllZero(bitmap)) bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Folder(dataDir));
        string name = NewId.Make() + ".png";
        using var file = File.Create(Path.Combine(Folder(dataDir), name));
        encoder.Save(file);
        return name;
    }

    private static bool AlphaAllZero(BitmapSource bitmap)
    {
        int stride = bitmap.PixelWidth * 4;
        var row = new byte[stride];
        int step = Math.Max(1, bitmap.PixelHeight / 64);
        for (int y = 0; y < bitmap.PixelHeight; y += step)
        {
            bitmap.CopyPixels(new Int32Rect(0, y, bitmap.PixelWidth, 1), row, stride, 0);
            for (int x = 3; x < stride; x += 4) if (row[x] != 0) return false;
        }
        return true;
    }

    /// <summary>
    /// 启动时清掉没人用的图片文件。所有木板文件（包括备份和已删除木板的文件）里只要提到这个文件名就保留，
    /// 这样撤销删除、找回木板都不会丢图。刚生成不久的文件也不动。
    /// </summary>
    public static void CleanUp(string dataDir)
    {
        string folder = Folder(dataDir);
        if (!Directory.Exists(folder)) return;
        try
        {
            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string board in Directory.EnumerateFiles(dataDir, "board*"))
                foreach (Match m in Regex.Matches(File.ReadAllText(board), "\"(?:File|Image)\"\\s*:\\s*\"([^\"]+)\""))
                    referenced.Add(m.Groups[1].Value);

            foreach (string image in Directory.EnumerateFiles(folder))
            {
                if (referenced.Contains(Path.GetFileName(image))) continue;
                if (DateTime.Now - File.GetLastWriteTime(image) < TimeSpan.FromHours(1)) continue;
                File.Delete(image);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 清理失败不影响使用 */ }
    }

    /// <summary>读图的原始像素尺寸，不解码整张图。</summary>
    public static (int Width, int Height)? PixelSize(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>加载图片。maxWidth 限制解码宽度，板上的小图不用占整张原图的内存。</summary>
    public static BitmapSource? Load(string path, int maxWidth = 0)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad; // 读完就放开文件，不锁住
            if (maxWidth > 0) image.DecodePixelWidth = maxWidth;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}

/// <summary>
/// 板上的一张图：像素风的拍立得纸边，顶上一枚图钉，底下留白可以写一行说明。
/// 图片本身保持清晰（不做像素化），右下角的小三角可以拖动缩放。
/// </summary>
public sealed class PhotoView : Grid, ILinkableNode
{
    public const double MinWidth2 = 120, MaxWidth2 = 900;
    private const double Side = 12, Top = 26, Bottom = 40;

    public Photo Photo { get; }
    public string NodeId => Photo.Id;
    public string NodeKind => "photo";
    public FrameworkElement PinHandle => _pin;

    private readonly MainWindow _board;
    private readonly PixelFrame _frame;
    private readonly Image _pin;
    private readonly Border _picture;
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _captionArea = new() { Background = Brushes.Transparent, Height = Bottom - 8 };
    private readonly double _aspect = 0.75;

    public PhotoView(Photo photo, MainWindow board, string path)
    {
        Photo = photo;
        _board = board;
        Background = Brushes.Transparent;

        _frame = new PixelFrame { Fill = Pixel.Brush(0xFAF6EC), ShadowDepth = 3, Speckle = true };
        Children.Add(_frame);

        var body = new StackPanel { Margin = new Thickness(Side, Top, Side + 3, 0) };
        Children.Add(body);

        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _picture = new Border
        {
            BorderBrush = Pixel.Brush(0xD8CFC0),
            BorderThickness = new Thickness(1),
            Background = Pixel.Brush(0xE9E2D4),
            ClipToBounds = true,
            Child = _image,
        };
        body.Children.Add(_picture);

        if (PhotoStore.PixelSize(path) is { } size && size.Width > 0)
        {
            _aspect = (double)size.Height / size.Width;
            _image.Source = PhotoStore.Load(path, Math.Min(size.Width, 1600));
        }
        if (_image.Source is null)
        {
            _picture.Child = Ui.Text(L.T("图片文件丢失了"), Pixel.Muted);
            ((TextBlock)_picture.Child).Margin = new Thickness(10);
        }

        body.Children.Add(_captionArea);
        _captionArea.MouseLeftButtonDown += OnCaptionClick;
        MouseEnter += (_, _) => { if (_placeholder is not null) _placeholder.Visibility = Visibility.Visible; };
        MouseLeave += (_, _) => { if (_placeholder is not null) _placeholder.Visibility = Visibility.Hidden; };
        ShowCaption();

        _pin = Ui.Sprite(Pixel.Pin("todo"));
        _pin.HorizontalAlignment = HorizontalAlignment.Center;
        _pin.VerticalAlignment = VerticalAlignment.Top;
        _pin.Margin = new Thickness(0, 4, 3, 0);
        _pin.RenderTransform = new TranslateTransform();
        Children.Add(_pin);

        Children.Add(BuildGrip());
        AutomationProperties.SetName(this, L.T("图片"));
        ApplySize();
    }

    public Point PinAnchorIn(Canvas canvas) => LinkGeometry.PinCenter(_pin, canvas);

    public void SetLinkHighlight(bool target, bool inChain)
    {
        _frame.Lighten = target || inChain;
        _frame.Outline = target ? Pixel.Brush(0xC83E32) : inChain ? Pixel.Brush(0xE8A84A) : Pixel.Ink;
        ((TranslateTransform)_pin.RenderTransform).Y = target ? -3 : 0;
    }

    /// <summary>按当前宽度排版。长截图限制显示高度，只露出上面一截，看全图双击。</summary>
    private void ApplySize()
    {
        double w = Ui.Snap(Math.Clamp(Photo.Width, MinWidth2, MaxWidth2));
        double h = Ui.Snap(Math.Min(w * _aspect, w * 1.6));
        _picture.Width = w;
        _picture.Height = Math.Max(h, 40);
        _image.Width = w;
        Width = w + Side * 2 + 3;
        Height = _picture.Height + Top + Bottom + 3;
    }

    private TextBlock? _placeholder;
    private bool _editing;

    private void ShowCaption()
    {
        _editing = false;
        _captionArea.Children.Clear();
        bool empty = Photo.Caption.Length == 0;
        var text = Ui.Text(empty ? L.T("双击这里写说明") : Photo.Caption, empty ? Pixel.Brush(0xC4B59A) : Pixel.Ink, wrap: false);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(2, 0, 16, 0);
        // 空说明的提示只在鼠标停在图片上时出现，平时不打扰
        _placeholder = empty ? text : null;
        if (empty) text.Visibility = IsMouseOver ? Visibility.Visible : Visibility.Hidden;
        _captionArea.Children.Add(text);
    }

    private void OnCaptionClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || _editing) return;
        e.Handled = true;
        BeginEditCaption();
    }

    private void BeginEditCaption()
    {
        _editing = true;
        _placeholder = null;
        _captionArea.Children.Clear();
        var box = Ui.Input(Photo.Caption);
        box.AcceptsReturn = false;
        box.TextWrapping = TextWrapping.NoWrap;
        box.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(box, "PhotoCaption");
        _captionArea.Children.Add(box);
        box.Focus();
        box.CaretIndex = box.Text.Length;

        bool finished = false;
        void Finish(bool save)
        {
            if (finished) return;
            finished = true;
            if (save && box.Text.Trim() != Photo.Caption)
            {
                Photo.Caption = box.Text.Trim();
                _board.Save();
            }
            ShowCaption();
        }
        box.LostKeyboardFocus += (_, _) => Finish(true);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        };
    }

    /// <summary>右下角的缩放三角：按住拖动改变大小，比例不变。</summary>
    private FrameworkElement BuildGrip()
    {
        var grip = Ui.Sprite(Pixel.Sprite(
            "....o",
            "...oo",
            "..o.o",
            ".o.oo",
            "ooooo"));
        var host = new Border
        {
            Child = grip,
            Background = Brushes.Transparent,
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 5, 5),
            Cursor = Cursors.SizeNWSE,
        };
        AutomationProperties.SetName(host, L.T("缩放"));

        double startWidth = 0, startX = 0;
        bool resizing = false;
        host.MouseLeftButtonDown += (_, e) =>
        {
            resizing = true;
            startWidth = Photo.Width;
            startX = e.GetPosition(_board.WorldCanvas).X;
            host.CaptureMouse();
            e.Handled = true; // 不让外层把它当成拖动
        };
        host.MouseMove += (_, e) =>
        {
            if (!resizing) return;
            Photo.Width = Math.Clamp(startWidth + e.GetPosition(_board.WorldCanvas).X - startX, MinWidth2, MaxWidth2);
            ApplySize();
        };
        host.MouseLeftButtonUp += (_, e) =>
        {
            if (!resizing) return;
            resizing = false;
            host.ReleaseMouseCapture();
            Photo.Width = Ui.Snap(Photo.Width);
            ApplySize();
            _board.Save();
            e.Handled = true;
        };
        return host;
    }

    /// <summary>点到的是图片本身（不是说明或缩放角），双击时用来打开大图。</summary>
    public bool IsOnPicture(DependencyObject? source)
    {
        while (source is not null && source != this)
        {
            if (source == _picture) return true;
            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
}
