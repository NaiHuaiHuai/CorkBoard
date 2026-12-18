using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CorkBoard;

/// <summary>全部像素素材都由代码生成。1 个美术像素 = 2 个逻辑单位（150% 缩放下正好 3 个屏幕像素）。</summary>
public static class Pixel
{
    public const int U = 2;

    public static string[] MaterialNames => new[] { L.T("软木"), L.T("灰毛毡"), L.T("墨绿毛毡") };

    // ---------- 纹理 ----------

    public static ImageBrush TileBrush(BitmapSource bitmap)
    {
        var brush = new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, bitmap.PixelWidth * U, bitmap.PixelHeight * U),
            Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        brush.Freeze();
        return brush;
    }

    public static BitmapSource Material(int index) => index switch
    {
        1 => Felt(0x8B8A86, 0x9C9B96, 0x7A7975, 0x6B6A67, 11),
        2 => Felt(0x3F6650, 0x4B7560, 0x355943, 0x2B4B38, 23),
        _ => Cork(),
    };

    private static BitmapSource Cork()
    {
        // 大尺寸平铺、低反差底色，靠细碎颗粒表现软木，避免看出重复的大斑块
        const int size = 256;
        var rnd = new Random(7);
        uint[] palette = { 0xFFC29766, 0xFFC79C6B, 0xFFCDA372, 0xFFBC9160 };
        var px = new uint[size * size];
        var coarse = TileNoise(size, 64, rnd);

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double v = coarse[x, y] * 0.45 + rnd.NextDouble() * 0.55;
            px[y * size + x] = palette[Math.Clamp((int)(v * palette.Length), 0, palette.Length - 1)];
        }

        // 软木颗粒：深色和浅色的小碎块
        Blobs(px, size, rnd, 1100, 0xFFA67C4C, 3);
        Blobs(px, size, rnd, 520, 0xFF8A6238, 2);
        Blobs(px, size, rnd, 130, 0xFF6F4D2B, 2);
        Blobs(px, size, rnd, 620, 0xFFDDB788, 2);
        return Make(px, size, size);
    }

    private static BitmapSource Felt(int baseColor, int light, int dark, int deep, int seed)
    {
        const int size = 128;
        var rnd = new Random(seed);
        var px = new uint[size * size];
        Array.Fill(px, 0xFF000000u | (uint)baseColor);

        // 毛毡纤维：方向随机的短线
        for (int i = 0; i < 2600; i++)
        {
            uint c = 0xFF000000u | (uint)(rnd.Next(10) switch { < 4 => light, < 8 => dark, _ => deep });
            int x = rnd.Next(size), y = rnd.Next(size), len = rnd.Next(2, 6);
            int dx = rnd.Next(-1, 2), dy = rnd.Next(-1, 2);
            if (dx == 0 && dy == 0) dx = 1;
            for (int k = 0; k < len; k++)
                px[Mod(y + dy * k, size) * size + Mod(x + dx * k, size)] = c;
        }
        return Make(px, size, size);
    }

    public static BitmapSource Wood(bool vertical)
    {
        const int w = 128, h = 32;
        var rnd = new Random(31);
        uint[] tones = { 0xFF7B4E2B, 0xFF855631, 0xFF6F4526, 0xFF8F5F37 };
        var grid = new uint[w, h];
        for (int y = 0; y < h; y++)
        {
            uint tone = tones[(y / 3 + (y % 7 == 0 ? 1 : 0)) % tones.Length];
            for (int x = 0; x < w; x++) grid[x, y] = tone;
        }
        for (int i = 0; i < 90; i++)
        {
            uint c = rnd.Next(2) == 0 ? 0xFF5E3A1F : 0xFF9A6A40;
            int x = rnd.Next(w), y = rnd.Next(h), len = rnd.Next(6, 26);
            for (int k = 0; k < len; k++) grid[Mod(x + k, w), y] = c;
        }

        if (!vertical)
        {
            var px = new uint[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = grid[x, y];
            return Make(px, w, h);
        }
        var pv = new uint[w * h];
        for (int y = 0; y < w; y++) for (int x = 0; x < h; x++) pv[y * h + x] = grid[y, x];
        return Make(pv, h, w);
    }

    /// <summary>遮罩用的棋盘格，比纯半透明更有像素味。</summary>
    public static BitmapSource Dither()
    {
        uint a = 0xC0120A04, b = 0x70120A04;
        return Make(new[] { a, b, b, a }, 2, 2);
    }

    private static double[,] TileNoise(int size, int cells, Random rnd)
    {
        var lattice = new double[cells, cells];
        for (int y = 0; y < cells; y++) for (int x = 0; x < cells; x++) lattice[x, y] = rnd.NextDouble();
        var result = new double[size, size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double fx = x * (double)cells / size, fy = y * (double)cells / size;
            int x0 = (int)fx, y0 = (int)fy;
            double tx = fx - x0, ty = fy - y0;
            int x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
            result[x, y] = (lattice[x0, y0] * (1 - tx) + lattice[x1, y0] * tx) * (1 - ty) +
                           (lattice[x0, y1] * (1 - tx) + lattice[x1, y1] * tx) * ty;
        }
        return result;
    }

    private static void Blobs(uint[] px, int size, Random rnd, int count, uint color, int maxSize)
    {
        for (int i = 0; i < count; i++)
        {
            int x = rnd.Next(size), y = rnd.Next(size), n = rnd.Next(1, maxSize + 1);
            for (int k = 0; k < n; k++)
                px[Mod(y + rnd.Next(2) * (k % 2), size) * size + Mod(x + k, size)] = color;
        }
    }

    private static int Mod(int v, int m) => ((v % m) + m) % m;

    private static BitmapSource Make(uint[] px, int w, int h)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    // ---------- 小图标 ----------

    private static readonly Dictionary<char, uint> Base = new()
    {
        ['o'] = 0xFF3B2A16, // 轮廓
        ['w'] = 0xFFFFF8E6, // 纸白
        ['g'] = 0xFF4E9A4A, // 绿
        ['r'] = 0xFFC8503C, // 红
        ['R'] = 0xFFE8806A, // 红高光
        ['k'] = 0xFF4A3524, // 虫身
        ['y'] = 0xFFF1C83C, // 黄
        ['h'] = 0xFFFFF0A0, // 黄高光
        ['s'] = 0xFF8C8C94, // 金属
        ['b'] = 0xFF4A86B8, // 蓝
        ['B'] = 0xFF8CC0E8, // 蓝高光
        ['G'] = 0xFF8CD08A, // 绿高光
        ['Y'] = 0xFFFFE680,
        ['S'] = 0xFFC8C8D0, // 亮金属
        ['K'] = 0xFF2E2E36, // 黑钢
        ['A'] = 0xFF5A5A66,
        ['z'] = 0xFF1C1C22,
        ['q'] = 0xFF8E3526, // 红暗部
        ['n'] = 0xFF2F5F88, // 蓝暗部
        ['e'] = 0xFF2F6E2E, // 绿暗部
    };

    /// <summary>
    /// 胶带座（俯视角，竖放，28×56）：照用户给的参考图画的，三帧只差胶带卷上反光条的位置，
    /// 交替切换就像胶带卷在转。图由 Assets/make-dispenser.py 生成，胶带从顶端锯齿刀的正中拉出来（TapeExit）。
    /// </summary>
    public static BitmapSource Dispenser(int frame)
    {
        int index = ((frame % 3) + 3) % 3;
        return DispenserFrames[index] ??= LoadAsset($"dispenser{index}.png");
    }

    private static readonly BitmapSource?[] DispenserFrames = new BitmapSource?[3];

    private static BitmapSource LoadAsset(string name)
    {
        var image = new BitmapImage(new Uri($"pack://application:,,,/Assets/{name}"));
        image.Freeze();
        return image;
    }

    /// <summary>
    /// 侧面抽屉的前板（俯视角）：14 像素宽，h 像素高。左边 9 列是抽屉前板的顶面（木头），
    /// 右边 5 列是伸出来的铜拉手。前板上方一块小铜牌写着里面收了几张。
    /// </summary>
    public static BitmapSource DrawerFront(int h, int count, bool lit)
    {
        const int w = 18, panel = 12;
        var px = new uint[w * h];
        void P(int x, int y, uint c) { if (x >= 0 && x < w && y >= 0 && y < h) px[y * w + x] = c; }
        void R(int x, int y, int rw, int rh, uint c) { for (int j = y; j < y + rh; j++) for (int i = x; i < x + rw; i++) P(i, j, c); }
        const uint outline = 0xFF2B1B10, brassDark = 0xFF8A6A1E;
        uint wood = lit ? 0xFFD9A066 : 0xFFC48A50, woodLight = lit ? 0xFFF0C080 : 0xFFDDA468, woodDark = 0xFF8E5C32, grain = 0xFFA87443;
        uint brass = lit ? 0xFFFFD45A : 0xFFE3B341, brassLight = 0xFFFFF0B0;

        // 前板顶面：比箱体厚，木纹竖着走
        R(0, 0, panel, h, outline);
        R(1, 1, panel - 2, h - 2, wood);
        R(1, 1, 2, h - 2, woodDark);              // 和箱体的接缝
        R(panel - 3, 1, 2, h - 2, woodLight);     // 朝外的边亮一点
        for (int y = 5; y < h - 5; y += 7) R(4 + (y / 7) % 4, y, 1, 3, grain);

        // 数字铜牌另外用像素字叠在上面（MainWindow.Drawer），这里不画

        // 铜拉手：上下两个脚伸出来，外面一根粗竖杆
        int mid = h / 2 + 6, half = Math.Clamp(h / 6, 10, 20);
        foreach (int y in new[] { mid - half, mid + half - 3 })
        {
            R(panel - 1, y - 1, 5, 5, outline);
            R(panel, y, 3, 3, brassDark);
        }
        R(panel + 2, mid - half - 2, 4, half * 2 + 3, outline);
        R(panel + 3, mid - half - 1, 2, half * 2 + 1, brass);
        R(panel + 3, mid - half - 1, 1, half * 2 + 1, brassLight);
        return Make(px, w, h);
    }

    /// <summary>3×5 的小数字，居中画在 (cx, y)。</summary>
    private static void DrawNumber(uint[] px, int w, int value, int cx, int y, uint color)
    {
        string[] glyphs =
        {
            "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
            "111100111001111", "111100111101111", "111001001010010", "111101111101111", "111101111001111",
        };
        string digits = value.ToString();
        int width = digits.Length * 4 - 1, x0 = cx - width / 2;
        for (int k = 0; k < digits.Length; k++)
        {
            string g = glyphs[digits[k] - '0'];
            for (int j = 0; j < 5; j++)
            for (int i = 0; i < 3; i++)
                if (g[j * 3 + i] == '1')
                {
                    int x = x0 + k * 4 + i, yy = y + j;
                    if (x >= 0 && x < w && yy >= 0 && yy * w + x < px.Length) px[yy * w + x] = color;
                }
        }
    }

    /// <summary>长尾夹，四种颜色轮换。</summary>
    public static BitmapSource ClipSprite(int color)
    {
        var (main, high, dark) = (((color % 4) + 4) % 4) switch
        {
            0 => ('K', 'A', 'z'),
            1 => ('r', 'R', 'q'),
            2 => ('b', 'B', 'n'),
            _ => ('g', 'G', 'e'),
        };
        return Sprite(new[]
        {
            "......SSSSSSSSSSSS......",
            ".....SS..........SS.....",
            ".....S............S.....",
            ".....S............S.....",
            ".....S............S.....",
            "...ooSooooooooooooSoo...",
            "..oHHHHHHHHHHHHHHHHHHo..",
            ".oHMMMMMMMMMMMMMMMMMMMo.",
            ".oMMMMMMMMMMMMMMMMMMMMo.",
            ".oMMMMMMMMMMMMMMMMMMMMo.",
            ".oDDDDDDDDDDDDDDDDDDDDo.",
            "..oooooooooooooooooooo..",
        }.Select(r => r.Replace('M', main).Replace('H', high).Replace('D', dark)).ToArray());
    }

    public static BitmapSource Sprite(params string[] rows)
    {
        int h = rows.Length, w = rows[0].Length;
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            char c = rows[y][x];
            px[y * w + x] = c == '.' ? 0u : Base[c];
        }
        return Make(px, w, h);
    }

    private static string[] PinRows(char main, char high) => new[]
    {
        "...ooo...",
        "..oHMMo..",
        ".oHMMMMo.",
        ".oMMMMMo.",
        "..oMMMo..",
        "...ooo...",
        "....s....",
        "....s....",
    }.Select(r => r.Replace('M', main).Replace('H', high)).ToArray();

    public static BitmapSource Pin(string kind) => kind switch
    {
        "bug" => Sprite(PinRows('r', 'R')),
        "idea" => Sprite(PinRows('y', 'Y')),
        "todo" => Sprite(PinRows('b', 'B')),
        "green" => Sprite(PinRows('g', 'G')),
        _ => Sprite(PinRows('r', 'R')),
    };

    public static readonly BitmapSource CheckEmpty = Sprite(
        "ooooooooo",
        "owwwwwwwo",
        "owwwwwwwo",
        "owwwwwwwo",
        "owwwwwwwo",
        "owwwwwwwo",
        "owwwwwwwo",
        "owwwwwwwo",
        "ooooooooo");

    public static readonly BitmapSource CheckDone = Sprite(
        "ooooooooo",
        "owwwwwwgo",
        "owwwwwggo",
        "owwwwggwo",
        "ogwwggwwo",
        "oggggwwwo",
        "owgggwwwo",
        "owwgwwwwo",
        "ooooooooo");

    public static readonly BitmapSource CheckStruck = Sprite(
        "ooooooooo",
        "orwwwwwro",
        "owrwwwrwo",
        "owwrwrwwo",
        "owwwrwwwo",
        "owwrwrwwo",
        "owrwwwrwo",
        "orwwwwwro",
        "ooooooooo");

    public static BitmapSource KindIcon(string kind) => kind switch
    {
        "bug" => Sprite(
            "r.......r",
            ".r.kkk.r.",
            "..kkkkk..",
            "rrkrkrkrr",
            "..krkrk..",
            "rrkkkkkrr",
            "..kkkkk..",
            ".r.kkk.r.",
            "r.......r"),
        "idea" => Sprite(
            "...ooo...",
            "..oyyyo..",
            ".oyhhyyo.",
            ".oyhyyyo.",
            ".oyyyyyo.",
            "..oyyyo..",
            "...sss...",
            "...sss...",
            "....s...."),
        "todo" => CheckDone,
        _ => Sprite(
            ".........",
            ".ooooooo.",
            ".owwwwwo.",
            ".oboobwo.",
            ".owwwwwo.",
            ".obooowo.",
            ".owwwwwo.",
            ".ooooooo.",
            "........."),
    };

    /// <summary>小便签图标，用于窗口和托盘。</summary>
    public static readonly string[] AppIconRows =
    {
        // 18×18，图案填满画布，放到任务栏才不会显小。改动时要同步重新生成 Assets\app.ico
        ".......oooo.......",
        "......oRRrro......",
        "......orrrro......",
        "oooooooorroooooooo",
        "oYYYYYYYssYYYYYYYo",
        "oyyyyyyyyyyyyyyyyo",
        "oyoooooooooooooyyo",
        "oyyyyyyyyyyyyyyyyo",
        "oyoooooooooooyyyyo",
        "oyyyyyyyyyyyyyyyyo",
        "oyoooooooooooooyyo",
        "oyyyyyyyyyyyyyyyyo",
        "oyooooooooyyyyyyyo",
        "oyyyyyyyyyyyyyoooo",
        "oyyyyyyyyyyyyyohho",
        "oyyyyyyyyyyyyyoho.",
        "oyyyyyyyyyyyyyoo..",
        "ooooooooooooooo...",
    };

    public static readonly BitmapSource AppIcon = Sprite(AppIconRows);

    // ---------- 颜色 ----------

    public static SolidColorBrush Brush(uint rgb)
    {
        var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        b.Freeze();
        return b;
    }

    public static readonly SolidColorBrush Ink = Brush(0x3B2A16);
    public static readonly SolidColorBrush Muted = Brush(0x8A7555);
    public static readonly SolidColorBrush Paper = Brush(0xF3E8CF);
    public static readonly SolidColorBrush Red = Brush(0xB8402E);
    public static readonly SolidColorBrush Green = Brush(0x3F8A42);
    public static readonly SolidColorBrush Term = Brush(0x2B2A33);
    public static readonly SolidColorBrush TermText = Brush(0xA6E89A);

    public static readonly SolidColorBrush[] NoteColors =
    {
        Brush(0xF7E27A), // 黄
        Brush(0xF6B8BC), // 粉
        Brush(0xBCE28F), // 绿
        Brush(0xAEDCF0), // 蓝
    };

    public static SolidColorBrush KindBrush(string kind) => kind switch
    {
        "bug" => Brush(0xC8503C),
        "idea" => Brush(0xD99A26),
        "todo" => Brush(0x4A86B8),
        _ => Brush(0x8A7555),
    };

    public static string KindLabel(string kind) => kind switch
    {
        "bug" => "BUG",
        "idea" => L.T("灵感"),
        "todo" => L.T("待办"),
        _ => L.T("其他"),
    };

    public static string DoneLabel(string kind) => kind switch
    {
        "bug" => L.T("已修复"),
        "idea" => L.T("已采用"),
        _ => L.T("已完成"),
    };
}

/// <summary>可任意尺寸的像素纸片或按钮底板：缺角、硬阴影、折角、胶带带、纸面杂点都逐像素绘制。</summary>
public sealed class PixelFrame : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = Reg(nameof(Fill), typeof(Brush), Pixel.Paper);
    public static readonly DependencyProperty OutlineProperty = Reg(nameof(Outline), typeof(Brush), Pixel.Ink);
    public static readonly DependencyProperty ShadowDepthProperty = Reg(nameof(ShadowDepth), typeof(int), 2);
    public static readonly DependencyProperty DogEarProperty = Reg(nameof(DogEar), typeof(int), 0);
    public static readonly DependencyProperty BandProperty = Reg(nameof(Band), typeof(int), 0);
    public static readonly DependencyProperty SpeckleProperty = Reg(nameof(Speckle), typeof(bool), false);
    public static readonly DependencyProperty HolesProperty = Reg(nameof(Holes), typeof(bool), false);
    public static readonly DependencyProperty LightenProperty = Reg(nameof(Lighten), typeof(bool), false);

    private static DependencyProperty Reg(string name, Type type, object def) =>
        DependencyProperty.Register(name, type, typeof(PixelFrame), new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Outline { get => (Brush)GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    public int ShadowDepth { get => (int)GetValue(ShadowDepthProperty); set => SetValue(ShadowDepthProperty, value); }
    public int DogEar { get => (int)GetValue(DogEarProperty); set => SetValue(DogEarProperty, value); }
    public int Band { get => (int)GetValue(BandProperty); set => SetValue(BandProperty, value); }
    public bool Speckle { get => (bool)GetValue(SpeckleProperty); set => SetValue(SpeckleProperty, value); }
    public bool Holes { get => (bool)GetValue(HolesProperty); set => SetValue(HolesProperty, value); }
    public bool Lighten { get => (bool)GetValue(LightenProperty); set => SetValue(LightenProperty, value); }

    private static readonly SolidColorBrush ShadowBrush = MakeShadow();

    private static SolidColorBrush MakeShadow()
    {
        var b = new SolidColorBrush(Color.FromArgb(0x70, 0x20, 0x10, 0x04));
        b.Freeze();
        return b;
    }

    public PixelFrame()
    {
        SnapsToDevicePixels = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        IsHitTestVisible = true;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        int u = Pixel.U;
        int total = (int)(ActualWidth / u), totalH = (int)(ActualHeight / u);
        int s = ShadowDepth, w = total - s, h = totalH - s;
        if (w < 4 || h < 4) return;

        Color baseColor = Fill is SolidColorBrush sb ? sb.Color : Colors.Beige;
        if (Lighten) baseColor = Mix(baseColor, Colors.White, 0.22);
        var fill = Solid(baseColor);
        var light = Solid(Mix(baseColor, Colors.White, 0.4));
        var dark = Solid(Mix(baseColor, Colors.Black, 0.16));
        var deep = Solid(Mix(baseColor, Colors.Black, 0.3));
        int ear = Math.Min(DogEar, Math.Min(w, h) - 2);

        void Block(int x, int y, int bw, int bh, Brush b)
        {
            if (bw > 0 && bh > 0) dc.DrawRectangle(b, null, new Rect(x * u, y * u, bw * u, bh * u));
        }

        // 每一行右端的位置：缺角和折角都靠它形成阶梯
        int RowEnd(int y)
        {
            int end = y == 0 || y == h - 1 ? w - 1 : w;
            if (ear > 0 && y >= h - ear) end = w - (y - (h - ear));
            return end;
        }
        int RowStart(int y) => y == 0 || y == h - 1 ? 1 : 0;

        if (s > 0)
            for (int y = 0; y < h; y++)
                Block(RowStart(y) + s, y + s, RowEnd(y) - RowStart(y), 1, ShadowBrush);

        var outline = Outline;
        for (int y = 0; y < h; y++)
            Block(RowStart(y), y, RowEnd(y) - RowStart(y), 1, outline);

        for (int y = 1; y < h - 1; y++)
        {
            int end = RowEnd(y) - 1;
            Block(1, y, end - 1, 1, fill);
            Block(end - 1, y, 1, 1, dark);
            Block(1, y, 1, 1, light);
        }
        Block(1, 1, w - 2, 1, light);
        if (ear == 0) Block(1, h - 2, w - 2, 1, dark);
        else Block(1, h - 2, w - ear - 1, 1, dark);

        if (Band > 0) Block(2, 2, w - 4, Band, dark);

        if (Speckle)
        {
            var rnd = new Random(w * 31 + h);
            int count = w * h / 110;
            for (int i = 0; i < count; i++)
            {
                int x = rnd.Next(2, w - 2), y = rnd.Next(2, h - 2);
                if (x < RowEnd(y) - 2) Block(x, y, 1, 1, dark);
            }
        }

        if (Holes)
        {
            for (int x = 6; x < w - 8; x += 8)
            {
                Block(x, 2, 3, 3, deep);
                Block(x, 2, 3, 1, outline);
            }
        }

        if (ear > 0)
        {
            // 折起来的小角
            for (int r = 0; r < ear; r++)
            {
                int y = h - ear + r;
                int end = RowEnd(y) - 1;
                Block(w - ear, y, end - (w - ear), 1, deep);
                Block(w - ear, y, 1, 1, outline);
            }
            Block(w - ear, h - ear - 1, ear, 1, outline);
        }
    }
}
