using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace CorkBoard;

/// <summary>贴图片：Ctrl+V 粘贴截图、从文件夹拖进来、板面右键菜单，以及双击看大图。</summary>
public partial class MainWindow
{
    private Point? _menuPoint;

    private List<Photo> Photos => Data.Photos ??= new();

    private void InitPhotos()
    {
        BoardHost.AllowDrop = true;
        BoardHost.DragOver += (_, e) =>
        {
            e.Effects = CanDropImage(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        BoardHost.Drop += (_, e) =>
        {
            e.Handled = true;
            var at = e.GetPosition(BoardCanvas);
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddImageFiles(files, at);
            else if (e.Data.GetData(DataFormats.Bitmap) is BitmapSource bitmap) AddPhotos(new[] { PhotoStore.ImportBitmap(_store.Dir, bitmap) }, at, 0);
        };

        // 板面空白处右键：粘贴图片、选择图片文件、导出思维导图、视角控制
        var menu = new ContextMenu { Style = Ui.Style("PixelMenu") };
        var paste = MenuEntry(L.T("粘贴图片"), "BoardPaste", () => PasteImage(_menuPoint));
        menu.Items.Add(paste);
        menu.Items.Add(MenuEntry(L.T("选择图片文件…"), "BoardPickImage", () => PickImageFiles(_menuPoint)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("复制思维导图（AI Markdown）"), "BoardCopyMd",
            () => CopyToClipboard(BoardGraph.ExportMarkdown(Data, _store.Current.Name), L.T("已复制思维导图（Markdown）"))));
        menu.Items.Add(MenuEntry(L.T("复制思维导图（AI JSON）"), "BoardCopyJson",
            () => CopyToClipboard(BoardGraph.ExportJson(Data, _store.Current.Name), L.T("已复制思维导图（JSON）"))));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("居中显示全部"), "BoardFitAll", FitAllNodes));
        menu.Items.Add(MenuEntry(L.T("回到 100% 与原点"), "BoardResetCam", ResetCamera));
        menu.Opened += (_, _) =>
        {
            paste.Header = L.T($"粘贴图片  {Shortcuts.Label(Shortcuts.PasteImage)}");
            paste.IsEnabled = ClipboardHasImage();
        };
        menu.PlacementTarget = BoardViewport;
        // 只在点到空白底板时弹出；拖动平移画布后 _suppressContextMenu 会阻止弹出
        BoardViewport.MouseRightButtonUp += (_, e) =>
        {
            if (_suppressContextMenu)
            {
                _suppressContextMenu = false;
                e.Handled = true;
                return;
            }
            if (e.OriginalSource != BoardViewport) return;
            _menuPoint = ViewportToWorld(e.GetPosition(BoardViewport));
            menu.IsOpen = true;
            e.Handled = true;
        };
    }

    private static bool CanDropImage(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is string[] files) return files.Any(PhotoStore.LooksLikeImage);
        return data.GetDataPresent(DataFormats.Bitmap);
    }

    private static bool ClipboardHasImage()
    {
        try
        {
            if (Clipboard.ContainsImage() || Clipboard.ContainsData("PNG")) return true;
            return Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Cast<string>().Any(PhotoStore.LooksLikeImage);
        }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }

    /// <summary>
    /// 粘贴剪贴板里的图片。按这个顺序找：复制的图片文件 → PNG 数据（保留透明） → 普通位图（截图工具）。
    /// 返回是否有图片可贴。
    /// </summary>
    private bool PasteImage(Point? at)
    {
        var point = at ?? PastePoint();
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().Where(PhotoStore.LooksLikeImage).ToArray();
                if (files.Length > 0) { AddImageFiles(files, point); return true; }
            }
            if (Clipboard.GetData("PNG") is MemoryStream png && PhotoStore.ImportPngBytes(_store.Dir, png.ToArray()) is { } pngName)
            {
                AddPhotos(new[] { pngName }, point, 0);
                return true;
            }
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bitmap)
            {
                AddPhotos(new[] { PhotoStore.ImportBitmap(_store.Dir, bitmap) }, point, 0);
                return true;
            }
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Toast(L.T("剪贴板被其他程序占用，请再试一次"));
            return true;
        }
        Toast(L.T("剪贴板里没有图片"));
        return false;
    }

    /// <summary>速记便签里贴的图：把剪贴板里的第一张图片存进来，返回文件名。没有图片时返回 null。</summary>
    public string? ImportClipboardImage()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
                foreach (string file in Clipboard.GetFileDropList().Cast<string>().Where(PhotoStore.LooksLikeImage))
                    if (PhotoStore.ImportFile(_store.Dir, file, out _) is { } name) return name;
            if (Clipboard.GetData("PNG") is MemoryStream png && PhotoStore.ImportPngBytes(_store.Dir, png.ToArray()) is { } pngName)
                return pngName;
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bitmap)
                return PhotoStore.ImportBitmap(_store.Dir, bitmap);
        }
        catch (System.Runtime.InteropServices.COMException) { }
        return null;
    }

    public string? ImportImageFile(string path) => PhotoStore.ImportFile(_store.Dir, path, out _);

    /// <summary>板上看得到的区域中间（截图、速记便签带图时贴在这里）。</summary>
    private Point ViewCenter() => ViewCenterWorld();

    /// <summary>截图热键框好的图。</summary>
    public void AddCapturedPhoto(BitmapSource crop, string caption)
    {
        string name = PhotoStore.ImportBitmap(_store.Dir, crop);
        AddPhotos(new[] { name }, ViewCenter(), 0, caption, reveal: true);
    }

    /// <summary>速记便签里贴了图：便签文字当说明。</summary>
    public void AddQuickPhoto(string name, string caption)
    {
        AddPhotos(new[] { name }, ViewCenter(), 0, caption, reveal: true);
    }

    /// <summary>Ctrl+V 时贴在鼠标位置；鼠标不在板上就贴在看得到的区域中间。</summary>
    private Point PastePoint()
    {
        var mouse = Mouse.GetPosition(BoardViewport);
        if (mouse.X >= 0 && mouse.Y >= 0 && mouse.X < BoardViewport.ActualWidth && mouse.Y < BoardViewport.ActualHeight)
            return ViewportToWorld(mouse);
        return ViewCenterWorld();
    }

    private void PickImageFiles(Point? at)
    {
        var dialog = new OpenFileDialog
        {
            Title = L.T("选择要钉到板上的图片"),
            Multiselect = true,
            Filter = L.T("图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp"),
        };
        if (dialog.ShowDialog(this) == true) AddImageFiles(dialog.FileNames, at ?? PastePoint());
    }

    private void AddImageFiles(string[] files, Point at)
    {
        var added = new List<string>();
        var problems = new List<string>();
        foreach (string file in files)
        {
            if (PhotoStore.ImportFile(_store.Dir, file, out string? problem) is { } name) added.Add(name);
            else problems.Add(L.T($"{Path.GetFileName(file)}（{problem}）"));
        }
        AddPhotos(added, at, problems.Count);
        if (problems.Count > 0 && added.Count == 0) Toast(L.T($"没有贴上：{L.Join(problems.Take(2))}"));
    }

    /// <summary>把导入好的图片钉到板上。几张一起时稍微错开，像随手一叠放上去。</summary>
    private void AddPhotos(IReadOnlyList<string> names, Point at, int skipped, string caption = "", bool reveal = false)
    {
        if (names.Count == 0) return;
        var added = new List<Photo>();
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        for (int i = 0; i < names.Count; i++)
        {
            var photo = new Photo { File = names[i], Caption = caption };
            added.Add(photo);
            // 小图按原尺寸显示，大图默认缩到 260 宽
            if (PhotoStore.PixelSize(PhotoStore.PathOf(_store.Dir, photo)) is { } size)
                photo.Width = Ui.Snap(Math.Clamp(size.Width / scale, PhotoView.MinWidth2, 260));
            (photo.X, photo.Y) = BoardPlacement.SafeCoords(
                Ui.Snap(at.X - photo.Width / 2 - 12 + i * 24),
                Ui.Snap(at.Y - 40 + i * 24));
            Photos.Add(photo);
        }
        Save();
        Rebuild();
        if (reveal)
            // 先列出来再闪：闪烁框会加进同一个画布
            foreach (var view in BoardCanvas.Children.OfType<PhotoView>().Where(v => added.Contains(v.Photo)).ToList()) Reveal(view);
        Toast(skipped > 0 ? L.T($"贴上了 {names.Count} 张图片，{skipped} 个文件没贴上") : names.Count == 1 ? L.T("图片贴上了") : L.T($"贴上了 {names.Count} 张图片"));
    }

    private void AddPhoto(Photo photo)
    {
        var view = new PhotoView(photo, this, PhotoStore.PathOf(_store.Dir, photo));
        Place(view, photo.X, photo.Y);
        BindNodeLinks(view, view);
        view.MouseLeftButtonDown += (_, e) =>
        {
            BringToFront(view);
            if (e.ClickCount == 2 && view.IsOnPicture(e.OriginalSource as DependencyObject))
            {
                e.Handled = true;
                ShowPhoto(photo);
            }
        };

        var menu = new ContextMenu { Style = Ui.Style("PixelMenu") };
        menu.Items.Add(MenuEntry(L.T("看大图"), "PhotoOpen", () => ShowPhoto(photo)));
        menu.Items.Add(MenuEntry(L.T("删除"), "MenuDelete", () => DeletePhoto(photo, view)));
        view.ContextMenu = menu;

        Ui.MakeDraggable(view, view, BoardCanvas,
            done: (x, y, p) =>
            {
                HighlightDrop(null);
                view.Opacity = 1;
                if (ClipAt(p) is { } target)
                {
                    AttachPhoto(photo, target.Model);
                    return;
                }
                (photo.X, photo.Y) = BoardPlacement.SafeCoords(x, y);
                SaveMoved();
            },
            moved: p =>
            {
                // 和便签一样：悬在夹子上时变半透明，看得到夹子抬起来
                var target = ClipAt(p);
                HighlightDrop(target);
                view.Opacity = target is null ? 1 : 0.55;
                PositionLinks();
            },
            cancelled: () =>
            {
                HighlightDrop(null);
                view.Opacity = 1;
                PositionLinks();
            });
    }

    private void DeletePhoto(Photo photo, FrameworkElement view)
    {
        int index = Photos.IndexOf(photo);
        if (index < 0) return;
        var links = Links.Where(l => l.From == photo.Id || l.To == photo.Id).ToList();
        // 图片文件先留着，撤销时还要用；没人用的文件会在下次启动时清掉
        DropOff(view,
            () =>
            {
                Photos.Remove(photo);
                if (Photos.Count == 0) Data.Photos = null;
                foreach (var l in links) RemoveLink(l);
            },
            () =>
            {
                Photos.Insert(Math.Min(index, Photos.Count), photo);
                RestoreLinks(links);
            },
            L.T("图片掉下去了"));
    }

    // ---------- 看大图 ----------

    /// <param name="back">关掉大图后回到哪里（从夹子里打开时回到夹子）。</param>
    /// <summary>标记好的新图：钉在原图右下方一点，说明沿用原图的，原图不动。</summary>
    private void AddMarkedPhoto(Photo original, string name)
    {
        var copy = new Photo
        {
            File = name,
            Caption = original.Caption,
            Width = original.Width,
            X = Ui.Snap(original.X + 28),
            Y = Ui.Snap(original.Y + 28),
        };
        int index = Photos.IndexOf(original);
        Photos.Insert(index < 0 ? Photos.Count : index + 1, copy);
        Save();
        Rebuild();
        RevealWhere<PhotoView>(v => v.Photo == copy);
        Toast(L.T("标记好了，另存成了一张新图，原图还在"));
    }

    /// <param name="saved">标记好另存的新图片文件名交给谁；不给时当作板上的相片，新图钉在原图旁边。</param>
    /// <remarks>
    /// 像素风“看片台”：顶栏左边是图片说明和尺寸，右边是缩放、标记、关闭。
    /// 进入标记后，左边一格一格滑出一块钉着图钉的纸质工具面板：工具、颜色、粗细、当前画笔、撤销清空、取消/另存。
    /// 快捷键：Ctrl+Z 撤销一笔，1-4 切换粗细，Esc 退出标记。
    /// </remarks>
    private void ShowPhoto(Photo photo, Action? back = null, Action<string>? saved = null)
    {
        saved ??= name => AddMarkedPhoto(photo, name);
        Action exitMarking = () => { };
        bool marking = false;
        void Close()
        {
            // 正在画标记时，Esc 先退出标记
            if (marking) { exitMarking(); return; }
            CloseOverlay();
            back?.Invoke();
        }

        var source = PhotoStore.Load(PhotoStore.PathOf(_store.Dir, photo));
        if (source is null)
        {
            Toast(L.T("图片文件丢失了"));
            return;
        }

        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // 100% 表示图片的一个像素对应屏幕的一个像素，截图里的小字最清楚
        double naturalW = source.PixelWidth / dpi, naturalH = source.PixelHeight / dpi;
        var zoom = new ScaleTransform();

        // ---------- 图片 + 标记层 + 接鼠标的层 ----------
        var image = new Image
        {
            Source = source, Width = naturalW, Height = naturalH, Stretch = Stretch.Fill,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetAutomationId(image, "PhotoImage");
        // 标记层：一格 = 原图 Cell 个像素，按真实格子大小铺，比图片多出的一点裁掉，预览和保存位置完全一致
        var annotator = new Annotator(source);
        double cellDip = annotator.Cell / dpi;
        var marks = new Image
        {
            Width = annotator.Columns * cellDip, Height = annotator.Rows * cellDip, Stretch = Stretch.Fill, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        RenderOptions.SetBitmapScalingMode(marks, BitmapScalingMode.NearestNeighbor);
        var surface = new Border
        {
            Background = Brushes.Transparent, Cursor = Cursors.Cross, Visibility = Visibility.Collapsed,
            Width = naturalW, Height = naturalH,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(surface, "MarkSurface");
        // 图片外面一圈白边和投影，像一张放在看片台上的照片
        var stack = new Grid { Width = naturalW, Height = naturalH, ClipToBounds = true };
        stack.Children.Add(image);
        stack.Children.Add(marks);
        stack.Children.Add(surface);
        var print = new Border
        {
            Child = stack,
            Background = Pixel.Brush(0xF4EFE4),
            BorderBrush = Pixel.Ink,
            BorderThickness = new Thickness(2),
            Padding = new Thickness(6),
            Margin = new Thickness(24),
            LayoutTransform = zoom,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var scroller = new ScrollViewer
        {
            Content = print,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        };
        // 看片台：深色桌面，带一圈内凹的边
        var desk = new Border
        {
            Background = Pixel.Brush(0x24222B),
            BorderBrush = Pixel.Brush(0x15141A),
            BorderThickness = new Thickness(4, 4, 2, 2),
            Child = scroller,
        };

        double width = Math.Max(760, ActualWidth - 100), height = Math.Max(480, ActualHeight - 120);
        var root = new Grid { Width = width, Height = height };
        root.Children.Add(new PixelFrame { Fill = Pixel.Brush(0x3A3542), ShadowDepth = 4, Speckle = true });
        var layout = new DockPanel { Margin = new Thickness(16, 12, 20, 18) };
        root.Children.Add(layout);

        // ---------- 顶栏 ----------
        // 右边三组，同一高度（40，含 4 的投影），图标都是像素画：
        //   缩放组：一条连在一起的纸片 [− | 100% | +] ┃ [适合 | 1:1]
        //   标记：橙色主按钮（铅笔 + 标记）
        //   关闭：正方形红按钮（像素 ×），和前面隔开一点
        TextBlock label = null!;   // 左边的尺寸小字，下面再赋值
        TextBlock readout = null!; // 缩放组中间的百分比
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(bar, Dock.Top);
        const double BarH = 40;

        var close = new Button { Style = Ui.Style("PixelBtn"), Background = Pixel.Brush(0xE08A74), Width = BarH, Height = BarH, Padding = new Thickness(0, 0, 4, 4), Content = Ui.Sprite(BarIcon("close")) };
        close.Click += (_, _) => Close();
        AutomationProperties.SetAutomationId(close, "PhotoClose");
        AutomationProperties.SetName(close, L.T("关闭"));
        close.Margin = new Thickness(20, 0, 0, 0);
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);

        var markFace = new StackPanel { Orientation = Orientation.Horizontal };
        var pencil = Ui.Sprite(BarIcon("pencil"));
        pencil.VerticalAlignment = VerticalAlignment.Center;
        pencil.Margin = new Thickness(0, 0, 8, 0);
        markFace.Children.Add(pencil);
        var markText = Ui.Text(L.T("标记"), Pixel.Ink, wrap: false);
        markText.VerticalAlignment = VerticalAlignment.Center;
        markFace.Children.Add(markText);
        // 定好最小宽度：“标记”和“标记中”切换时按钮不变宽，旁边的缩放组也就不会被推着跳
        var mark = new Button { Style = Ui.Style("PixelBtn"), Background = Pixel.Brush(0xE8A84A), Height = BarH, MinWidth = 120, Padding = new Thickness(16, 0, 20, 4), Content = markFace };
        AutomationProperties.SetAutomationId(mark, "PhotoMark");
        AutomationProperties.SetName(mark, L.T("标记"));
        mark.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(mark, Dock.Right);
        bar.Children.Add(mark);

        // 缩放组：一块纸片，里面几段；鼠标移上去那一段变浅黄
        var zoomGroup = new Grid { Height = BarH };
        zoomGroup.Children.Add(new PixelFrame { Fill = Pixel.Brush(0xF3E8CF), ShadowDepth = 2 });
        var segs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 2, 6, 6) };
        zoomGroup.Children.Add(segs);
        Button Seg(UIElement face, double width, string id, string name, Action click)
        {
            var b = new Button
            {
                Style = Ui.Style("BareBtn"), Padding = new Thickness(0), Width = width, Focusable = false,
                Background = Brushes.Transparent, Content = face,
            };
            b.MouseEnter += (_, _) => b.Background = Pixel.Brush(0xFFF1B8);
            b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
            b.Click += (_, _) => click();
            AutomationProperties.SetAutomationId(b, id);
            AutomationProperties.SetName(b, name);
            segs.Children.Add(b);
            return b;
        }
        void Divider(bool strong) => segs.Children.Add(new Border { Width = 2, Background = strong ? Pixel.Ink : Pixel.Brush(0xC9B994), Margin = strong ? new Thickness(0) : new Thickness(0, 6, 0, 6) });
        Seg(Ui.Sprite(BarIcon("minus")), 36, "PhotoZoomOut", L.T("缩小"), () => SetZoom(zoom.ScaleX * 0.8));
        Divider(false);
        readout = Ui.Text("100%", Pixel.Ink, wrap: false);
        readout.HorizontalAlignment = HorizontalAlignment.Center;
        readout.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(readout, "PhotoZoom");
        Seg(readout, 64, "PhotoZoomReset", L.T("原始大小"), () => SetZoom(1));
        Divider(false);
        Seg(Ui.Sprite(BarIcon("plus")), 36, "PhotoZoomIn", L.T("放大"), () => SetZoom(zoom.ScaleX * 1.25));
        Divider(true);
        Seg(Ui.Sprite(BarIcon("fit")), 40, "PhotoFit", L.T("适合窗口"), () => SetZoom(FitZoom()));
        Divider(false);
        Seg(Ui.Sprite(BarIcon("actual")), 44, "PhotoActual", L.T("原始大小 1:1"), () => SetZoom(1));
        DockPanel.SetDock(zoomGroup, Dock.Right);
        bar.Children.Add(zoomGroup);

        var titleBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Ui.Text(photo.Caption.Length > 0 ? photo.Caption : L.T("图片"), Pixel.Brush(0xFFE9C4), 24, wrap: false);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        titleBox.Children.Add(title);
        label = Ui.Text("", Pixel.Brush(0xB8AFC6), wrap: false);
        AutomationProperties.SetAutomationId(label, "PhotoSize");
        titleBox.Children.Add(label);
        bar.Children.Add(titleBox);
        layout.Children.Add(bar);

        // 标记时图片下面的一行提示
        string ViewHint = L.T("滚轮缩放   ·   放大后拖动查看   ·   Shift+滚轮 上下滚动");
        string MarkHint = L.T("在图片上拖动来画   ·   滚轮缩放   ·   中键拖动查看   ·   Ctrl+Z 撤销一笔   ·   1-4 粗细   ·   Esc 退出");
        var hint = Ui.Text(ViewHint, Pixel.Brush(0xB8AFC6), wrap: false);
        hint.Margin = new Thickness(0, 8, 0, 0);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        DockPanel.SetDock(hint, Dock.Bottom);
        layout.Children.Add(hint);

        // ---------- 左侧工具面板 ----------
        double toCell = 1 / cellDip;
        var kind = MarkKind.Circle;
        var color = Annotator.Red;
        int strokeWidth = 2;
        Point? start = null;
        Mark? pending = null;
        var kindButtons = new Dictionary<MarkKind, Button>();
        var colorButtons = new Dictionary<Color, Button>();
        var widthButtons = new Dictionary<int, Button>();
        var penPreview = new Canvas { Width = 196, Height = 30 };

        var panelHost = new Grid { Width = 0, ClipToBounds = true, Margin = new Thickness(0, 0, 0, 0) };
        DockPanel.SetDock(panelHost, Dock.Left);
        var panel = new Grid { Width = PanelWidth, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new TranslateTransform() };
        panel.Children.Add(new PixelFrame { Fill = Pixel.Paper, ShadowDepth = 3, Holes = true, Speckle = true });
        var pin = Ui.Sprite(Pixel.Pin("bug"));
        pin.HorizontalAlignment = HorizontalAlignment.Center;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(0, 2, 6, 0);
        panel.Children.Add(pin);
        // 面板分两段：上面放工具、颜色、粗细、画笔（放不下可以滚），下面固定放撤销清空和取消/另存
        var panelBody = new DockPanel { Margin = new Thickness(16, 26, 22, 16) };
        var actions = new StackPanel();
        DockPanel.SetDock(actions, Dock.Bottom);
        panelBody.Children.Add(actions);
        var tools = new StackPanel();
        var toolScroll = new ScrollViewer { Content = tools, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        panelBody.Children.Add(toolScroll);
        panel.Children.Add(panelBody);
        panelHost.Children.Add(panel);
        layout.Children.Add(panelHost);
        layout.Children.Add(desk);

        TextBlock Section(string text)
        {
            var t = Ui.Text(text, Pixel.Muted, wrap: false);
            t.Margin = new Thickness(0, tools.Children.Count == 0 ? 0 : 10, 0, 4);
            tools.Children.Add(t);
            return t;
        }
        // 选中的按钮：外面一圈亮黄框
        Border Frame(UIElement child) => new() { BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, Child = child };
        Button Pick(UIElement content, string id, string name, Action click)
        {
            var b = new Button { Style = Ui.Style("BareBtn"), Padding = new Thickness(0), Focusable = false, Content = Frame(content) };
            b.Click += (_, _) => click();
            AutomationProperties.SetAutomationId(b, id);
            AutomationProperties.SetName(b, name);
            return b;
        }
        void SetPicked(Button b, bool on)
        {
            ((Border)b.Content).BorderBrush = on ? Pixel.Brush(0xF7D154) : Brushes.Transparent;
            AutomationProperties.SetItemStatus(b, on ? "selected" : "");
        }

        Section(L.T("工具"));
        var kindRow = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (k, text, icon) in new[]
                 {
                     (MarkKind.Circle, L.T("圈"), ToolIcon(MarkKind.Circle)),
                     (MarkKind.Box, L.T("框"), ToolIcon(MarkKind.Box)),
                     (MarkKind.Arrow, L.T("箭头"), ToolIcon(MarkKind.Arrow)),
                 })
        {
            var face = new StackPanel { Width = 58, Margin = new Thickness(0, 4, 0, 2) };
            var img = Ui.Sprite(icon);
            img.HorizontalAlignment = HorizontalAlignment.Center;
            face.Children.Add(img);
            var t = Ui.Text(text, Pixel.Ink, wrap: false);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            face.Children.Add(t);
            var tile = new Border { Background = Pixel.Brush(0xEFE3C8), BorderBrush = Pixel.Ink, BorderThickness = new Thickness(2), Child = face };
            var b = Pick(tile, "Mark" + k, text, () => { kind = k; Highlight(); });
            b.Margin = new Thickness(0, 0, 4, 0);
            kindRow.Children.Add(b);
            kindButtons[k] = b;
        }
        tools.Children.Add(kindRow);

        Section(L.T("颜色"));
        var colorGrid = new UniformGrid { Columns = 4, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (c, name) in Annotator.Palette)
        {
            var chip = new Border { Width = 28, Height = 28, Background = new SolidColorBrush(c), BorderBrush = Pixel.Ink, BorderThickness = new Thickness(2) };
            var b = Pick(chip, "MarkColor" + name, name + L.T("色"), () => { color = c; Highlight(); });
            b.Margin = new Thickness(0, 0, 4, 4);
            colorGrid.Children.Add(b);
            colorButtons[c] = b;
        }
        tools.Children.Add(colorGrid);

        Section(L.T("粗细"));
        var widthRow = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (w, name) in Annotator.Widths)
        {
            var face = new StackPanel { Width = 38, Margin = new Thickness(0, 6, 0, 2) };
            face.Children.Add(new Border { Height = 18, Child = new Border { Width = 24, Height = w * 2 + 2, Background = Pixel.Ink, VerticalAlignment = VerticalAlignment.Center } });
            var t = Ui.Text(name, Pixel.Ink, wrap: false);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            face.Children.Add(t);
            var tile = new Border { Background = Pixel.Brush(0xEFE3C8), BorderBrush = Pixel.Ink, BorderThickness = new Thickness(2), Child = face };
            var b = Pick(tile, $"MarkWidth{w}", name, () => { strokeWidth = w; Highlight(); });
            b.Margin = new Thickness(0, 0, 1, 0);
            widthRow.Children.Add(b);
            widthButtons[w] = b;
        }
        tools.Children.Add(widthRow);

        Section(L.T("当前画笔"));
        tools.Children.Add(new Border { Background = Pixel.Brush(0xF8F4EA), BorderBrush = Pixel.Ink, BorderThickness = new Thickness(2), Child = penPreview, HorizontalAlignment = HorizontalAlignment.Left });

        var edits = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
        var undo = Ui.Btn(L.T("↶ 撤销"), () => UndoMark(), id: "MarkUndo");
        undo.Margin = new Thickness(0, 0, 4, 0);
        AutomationProperties.SetName(undo, L.T("撤销一笔"));
        edits.Children.Add(undo);
        var clear = Ui.Btn(L.T("清空"), () => { annotator.Marks.Clear(); Redraw(); }, id: "MarkClear");
        clear.Margin = new Thickness(4, 0, 0, 0);
        edits.Children.Add(clear);
        actions.Children.Add(edits);

        actions.Children.Add(new Border { Height = 2, Background = Pixel.Brush(0xD8C8A4), Margin = new Thickness(0, 10, 0, 10) });
        var saveMarks = Ui.Btn(L.T("另存一张"), () =>
        {
            if (annotator.Marks.Count == 0) { Toast(L.T("还没画标记")); return; }
            string name = PhotoStore.ImportBitmap(_store.Dir, annotator.Compose());
            marking = false;
            CloseOverlay();
            saved(name);
        }, Pixel.Brush(0xE8A84A), "MarkSave");
        var cancelMarks = Ui.Btn(L.T("取消"), () => exitMarking(), id: "MarkCancel");
        cancelMarks.Margin = new Thickness(0, 0, 4, 0);
        saveMarks.Margin = new Thickness(4, 0, 0, 0);
        var finish = new Grid();
        finish.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        finish.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        Grid.SetColumn(saveMarks, 1);
        finish.Children.Add(cancelMarks);
        finish.Children.Add(saveMarks);
        actions.Children.Add(finish);
        var saveTip = Ui.Text(L.T("另存成一张新图，原图不变。"), Pixel.Muted);
        saveTip.Margin = new Thickness(0, 6, 0, 0);
        actions.Children.Add(saveTip);

        void Redraw() => marks.Source = annotator.Marks.Count == 0 && pending is null ? null : annotator.Render(pending);
        void UndoMark()
        {
            if (annotator.Marks.Count > 0) annotator.Marks.RemoveAt(annotator.Marks.Count - 1);
            Redraw();
        }
        void Highlight()
        {
            foreach (var (k, b) in kindButtons) SetPicked(b, k == kind);
            foreach (var (c, b) in colorButtons) SetPicked(b, c == color);
            foreach (var (w, b) in widthButtons) SetPicked(b, w == strokeWidth);
            // 当前画笔：用选中的颜色、粗细画一笔像素线（带描边），和画到图上的一样
            penPreview.Children.Clear();
            double t = strokeWidth * 2 + 2;
            var outline = new Border { Width = 164 + 4, Height = t + 4, Background = new SolidColorBrush(Annotator.OutlineOf(color)) };
            Canvas.SetLeft(outline, 14);
            Canvas.SetTop(outline, Math.Round(15 - (t + 4) / 2));
            penPreview.Children.Add(outline);
            var stroke = new Border { Width = 164, Height = t, Background = new SolidColorBrush(color) };
            Canvas.SetLeft(stroke, 16);
            Canvas.SetTop(stroke, Math.Round(15 - t / 2));
            penPreview.Children.Add(stroke);
        }

        void EnterMarking()
        {
            marking = true;
            surface.Visibility = Visibility.Visible;
            hint.Text = MarkHint;
            markText.Text = L.T("标记中");
            mark.Background = Pixel.Brush(0xF7D154);
            Highlight();
            // 面板从左边一格一格滑出来
            panelHost.Width = PanelWidth + 14;
            panel.Margin = new Thickness(0, 0, 14, 0);
            var slide = new DoubleAnimationUsingKeyFrames();
            double[] steps = { -PanelWidth, -PanelWidth * 0.65, -PanelWidth * 0.3, -24, 4, 0 };
            for (int i = 0; i < steps.Length; i++)
                slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(steps[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 34))));
            ((TranslateTransform)panel.RenderTransform).BeginAnimation(TranslateTransform.XProperty, slide);
            // 面板占了位置，图片区变窄：重新按“适合窗口”缩放，不出滚动条
            Dispatcher.BeginInvoke(() => SetZoom(FitZoom()), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        mark.Click += (_, _) => { if (marking) exitMarking(); else EnterMarking(); };
        exitMarking = () =>
        {
            marking = false;
            annotator.Marks.Clear();
            pending = null;
            start = null;
            Redraw();
            surface.Visibility = Visibility.Collapsed;
            hint.Text = ViewHint;
            markText.Text = L.T("标记");
            mark.Background = Pixel.Brush(0xE8A84A);
            var slide = new DoubleAnimationUsingKeyFrames();
            double[] steps = { 0, -40, -PanelWidth * 0.5, -PanelWidth };
            for (int i = 0; i < steps.Length; i++)
                slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(steps[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 34))));
            slide.Completed += (_, _) =>
            {
                if (marking) return;
                panelHost.Width = 0;
                Dispatcher.BeginInvoke(() => SetZoom(FitZoom()), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            ((TranslateTransform)panel.RenderTransform).BeginAnimation(TranslateTransform.XProperty, slide);
        };

        // ---------- 画 ----------
        Point CellAt(MouseEventArgs e)
        {
            // 坐标按图片本身算（图片缩放、居中都不影响）
            var p = e.GetPosition(image);
            return new Point(Math.Round(Math.Clamp(p.X * toCell, 0, annotator.Columns - 1)), Math.Round(Math.Clamp(p.Y * toCell, 0, annotator.Rows - 1)));
        }
        surface.MouseLeftButtonDown += (_, e) =>
        {
            start = CellAt(e);
            surface.CaptureMouse();
            e.Handled = true;
        };
        surface.MouseMove += (_, e) =>
        {
            if (start is not { } from) return;
            pending = new Mark(kind, color, from, CellAt(e), strokeWidth);
            Redraw();
        };
        surface.MouseLeftButtonUp += (_, e) =>
        {
            if (start is not { } from) return;
            surface.ReleaseMouseCapture();
            var to = CellAt(e);
            start = null;
            pending = null;
            if ((to - from).Length >= 2) annotator.Marks.Add(new Mark(kind, color, from, to, strokeWidth));
            Redraw();
        };

        // ---------- 缩放 ----------
        double FitZoom()
        {
            double w = Math.Max(1, scroller.ViewportWidth > 0 ? scroller.ViewportWidth : width - 300) - 64;
            double h = Math.Max(1, scroller.ViewportHeight > 0 ? scroller.ViewportHeight : height - 120) - 64;
            return Math.Clamp(Math.Min(w / naturalW, h / naturalH), 0.1, 1);
        }
        void SetZoom(double value)
        {
            value = Math.Clamp(value, 0.1, 8);
            zoom.ScaleX = zoom.ScaleY = value;
            label.Text = L.T($"{source.PixelWidth} × {source.PixelHeight} 像素");
            readout.Text = $"{Math.Round(value * 100)}%";
        }
        // 滚轮直接缩放，以鼠标所在的位置为中心（指着哪里就放大哪里）；Shift+滚轮照常上下滚动长图
        scroller.PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                scroller.ScrollToVerticalOffset(scroller.VerticalOffset - e.Delta);
                e.Handled = true;
                return;
            }
            e.Handled = true;
            // 记下鼠标指着的是图片上的哪一点，缩放后算出这一点跑到了哪里，再把它滚回鼠标底下
            var m = e.GetPosition(scroller);
            var onImage = e.GetPosition(image);
            // 每一格滚轮放大或缩小一档；触控板的小幅滚动按比例算
            double steps = e.Delta / 120.0;
            SetZoom(zoom.ScaleX * Math.Pow(1.15, steps));
            scroller.UpdateLayout();
            var now = image.TranslatePoint(onImage, scroller);
            scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset + now.X - m.X);
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + now.Y - m.Y);
        };

        // 拖动看图：看图时按住左键拖，标记时（左键要画）按住中键拖
        Point? panFrom = null;
        double panX = 0, panY = 0;
        scroller.PreviewMouseDown += (_, e) =>
        {
            bool pan = marking ? e.ChangedButton == MouseButton.Middle : e.ChangedButton is MouseButton.Left or MouseButton.Middle;
            if (!pan || (scroller.ScrollableWidth <= 0 && scroller.ScrollableHeight <= 0)) return;
            // 点到滚动条上时照常拖滚动条
            if (e.OriginalSource is DependencyObject d && FindParent<System.Windows.Controls.Primitives.ScrollBar>(d) is not null) return;
            panFrom = e.GetPosition(scroller);
            panX = scroller.HorizontalOffset;
            panY = scroller.VerticalOffset;
            scroller.CaptureMouse();
            scroller.Cursor = Cursors.SizeAll;
            e.Handled = true;
        };
        scroller.PreviewMouseMove += (_, e) =>
        {
            if (panFrom is not { } from) return;
            var now = e.GetPosition(scroller);
            scroller.ScrollToHorizontalOffset(panX - (now.X - from.X));
            scroller.ScrollToVerticalOffset(panY - (now.Y - from.Y));
        };
        scroller.PreviewMouseUp += (_, e) =>
        {
            if (panFrom is null) return;
            panFrom = null;
            scroller.ReleaseMouseCapture();
            scroller.Cursor = null;
            e.Handled = true;
        };

        SetZoom(1);
        ShowRawOverlay(root, Close, key =>
        {
            if (!marking) return false;
            if (key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { UndoMark(); return true; }
            int index = key switch { Key.D1 or Key.NumPad1 => 0, Key.D2 or Key.NumPad2 => 1, Key.D3 or Key.NumPad3 => 2, Key.D4 or Key.NumPad4 => 3, _ => -1 };
            if (index >= 0) { strokeWidth = Annotator.Widths[index].Width; Highlight(); return true; }
            return false;
        });
        Dispatcher.BeginInvoke(() => SetZoom(FitZoom()), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private const double PanelWidth = 252;

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T found) return found;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>看图顶栏的像素图标（10×10 左右，线宽 2 格，显示时每格 2）。</summary>
    private static BitmapSource BarIcon(string name) => name switch
    {
        "minus" => Pixel.Sprite(
            "..........",
            "..........",
            "..........",
            "..........",
            ".oooooooo.",
            ".oooooooo.",
            "..........",
            "..........",
            "..........",
            ".........."),
        "plus" => Pixel.Sprite(
            "..........",
            "....oo....",
            "....oo....",
            "....oo....",
            ".oooooooo.",
            ".oooooooo.",
            "....oo....",
            "....oo....",
            "....oo....",
            ".........."),
        "fit" => Pixel.Sprite(
            "oooo..oooo",
            "oo......oo",
            "o........o",
            "...oooo...",
            "...o..o...",
            "...o..o...",
            "...oooo...",
            "o........o",
            "oo......oo",
            "oooo..oooo"),
        "actual" => Pixel.Sprite(
            ".oo.......oo.",
            "ooo..oo..ooo.",
            ".oo..oo...oo.",
            ".oo.......oo.",
            ".oo..oo...oo.",
            ".oo..oo...oo.",
            "oooo.....oooo"),
        "pencil" => Pixel.Sprite(
            ".......oo.",
            "......oooo",
            ".....oooo.",
            "....oooo..",
            "...oooo...",
            "..oooo....",
            ".oooo.....",
            ".ooo......",
            "oo........",
            "o........."),
        _ => Pixel.Sprite(
            "..........",
            ".oo....oo.",
            ".ooo..ooo.",
            "..oooooo..",
            "...oooo...",
            "...oooo...",
            "..oooooo..",
            ".ooo..ooo.",
            ".oo....oo.",
            ".........."),
    };

    /// <summary>标记工具的小图标（13×13 像素）。</summary>
    private static BitmapSource ToolIcon(MarkKind kind) => kind switch
    {
        MarkKind.Circle => Pixel.Sprite(
            "....ooooo....",
            "..oo.....oo..",
            ".o.........o.",
            ".o.........o.",
            "o...........o",
            "o...........o",
            "o...........o",
            "o...........o",
            "o...........o",
            ".o.........o.",
            ".o.........o.",
            "..oo.....oo..",
            "....ooooo...."),
        MarkKind.Box => Pixel.Sprite(
            "ooooooooooooo",
            "ooooooooooooo",
            "oo.........oo",
            "oo.........oo",
            "oo.........oo",
            "oo.........oo",
            "oo.........oo",
            "oo.........oo",
            "oo.........oo",
            "oo.........oo",
            "oo.........oo",
            "ooooooooooooo",
            "ooooooooooooo"),
        _ => Pixel.Sprite(
            "......ooooooo",
            ".........oooo",
            "........ooooo",
            ".......ooo.oo",
            "......ooo..oo",
            ".....ooo....o",
            "....ooo......",
            "...ooo.......",
            "..ooo........",
            ".ooo.........",
            "ooo..........",
            "oo...........",
            "o............"),
    };
}
