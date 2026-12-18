using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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

        // 板面空白处右键：粘贴图片、选择图片文件
        var menu = new ContextMenu { Style = Ui.Style("PixelMenu") };
        var paste = MenuEntry("粘贴图片", "BoardPaste", () => PasteImage(_menuPoint));
        menu.Items.Add(paste);
        menu.Items.Add(MenuEntry("选择图片文件…", "BoardPickImage", () => PickImageFiles(_menuPoint)));
        menu.Opened += (_, _) =>
        {
            paste.Header = $"粘贴图片  {Shortcuts.Label(Shortcuts.PasteImage)}";
            paste.IsEnabled = ClipboardHasImage();
        };
        menu.PlacementTarget = BoardCanvas;
        // 只在点到空白软木时弹出；不挂在 ContextMenu 属性上，免得挡住便签、清单、相片自己的右键菜单
        BoardCanvas.MouseRightButtonUp += (_, e) =>
        {
            if (e.OriginalSource != BoardCanvas) return;
            _menuPoint = e.GetPosition(BoardCanvas);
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
            Toast("剪贴板被其他程序占用，请再试一次");
            return true;
        }
        Toast("剪贴板里没有图片");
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
    private Point ViewCenter() =>
        new(Scroller.HorizontalOffset + Math.Max(300, Scroller.ViewportWidth) / 2, Scroller.VerticalOffset + Math.Max(300, Scroller.ViewportHeight) / 2);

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
        var mouse = Mouse.GetPosition(Scroller);
        if (mouse.X >= 0 && mouse.Y >= 0 && mouse.X < Scroller.ViewportWidth && mouse.Y < Scroller.ViewportHeight)
            return Mouse.GetPosition(BoardCanvas);
        return new Point(Scroller.HorizontalOffset + Scroller.ViewportWidth / 2, Scroller.VerticalOffset + Scroller.ViewportHeight / 2);
    }

    private void PickImageFiles(Point? at)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择要钉到板上的图片",
            Multiselect = true,
            Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp",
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
            else problems.Add($"{Path.GetFileName(file)}（{problem}）");
        }
        AddPhotos(added, at, problems.Count);
        if (problems.Count > 0 && added.Count == 0) Toast($"没有贴上：{string.Join("、", problems.Take(2))}");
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
            photo.X = Ui.Snap(Math.Max(0, at.X - photo.Width / 2 - 12 + i * 24));
            photo.Y = Ui.Snap(Math.Max(0, at.Y - 40 + i * 24));
            Photos.Add(photo);
        }
        Save();
        Rebuild();
        if (reveal)
            // 先列出来再闪：闪烁框会加进同一个画布
            foreach (var view in BoardCanvas.Children.OfType<PhotoView>().Where(v => added.Contains(v.Photo)).ToList()) Reveal(view);
        Toast(skipped > 0 ? $"贴上了 {names.Count} 张图片，{skipped} 个文件没贴上" : names.Count == 1 ? "图片贴上了" : $"贴上了 {names.Count} 张图片");
    }

    private void AddPhoto(Photo photo)
    {
        var view = new PhotoView(photo, this, PhotoStore.PathOf(_store.Dir, photo));
        Place(view, photo.X, photo.Y);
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
        menu.Items.Add(MenuEntry("看大图", "PhotoOpen", () => ShowPhoto(photo)));
        menu.Items.Add(MenuEntry("删除", "MenuDelete", () => DeletePhoto(photo, view)));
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
                photo.X = x;
                photo.Y = y;
                SaveMoved();
            },
            moved: p =>
            {
                // 和便签一样：悬在夹子上时变半透明，看得到夹子抬起来
                var target = ClipAt(p);
                HighlightDrop(target);
                view.Opacity = target is null ? 1 : 0.55;
            },
            cancelled: () =>
            {
                HighlightDrop(null);
                view.Opacity = 1;
            });
    }

    private void DeletePhoto(Photo photo, FrameworkElement view)
    {
        int index = Photos.IndexOf(photo);
        if (index < 0) return;
        // 图片文件先留着，撤销时还要用；没人用的文件会在下次启动时清掉
        DropOff(view,
            () =>
            {
                Photos.Remove(photo);
                if (Photos.Count == 0) Data.Photos = null;
            },
            () => Photos.Insert(Math.Min(index, Photos.Count), photo),
            "图片掉下去了");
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
        Toast("标记好了，另存成了一张新图，原图还在");
    }

    /// <param name="saved">标记好另存的新图片文件名交给谁；不给时当作板上的相片，新图钉在原图旁边。</param>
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
            Toast("图片文件丢失了");
            return;
        }

        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // 100% 表示图片的一个像素对应屏幕的一个像素，截图里的小字最清楚
        double naturalW = source.PixelWidth / dpi, naturalH = source.PixelHeight / dpi;
        var zoom = new ScaleTransform();
        // 下面的按钮会用到这几个本地函数和控件，先声明
        TextBlock label = null!;
        var image = new Image { Source = source, Width = naturalW, Height = naturalH, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetAutomationId(image, "PhotoImage");
        // 标记层盖在图片上，最近邻放大，线条是像素块
        var marks = new Image { Width = naturalW, Height = naturalH, Stretch = Stretch.Fill, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(marks, BitmapScalingMode.NearestNeighbor);
        var surface = new Border { Background = Brushes.Transparent, Cursor = Cursors.Cross, Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(surface, "MarkSurface");
        var stack = new Grid { LayoutTransform = zoom };
        stack.Children.Add(image);
        stack.Children.Add(marks);
        stack.Children.Add(surface);
        var scroller = new ScrollViewer
        {
            Content = stack,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Pixel.Brush(0x1E1D24),
            Focusable = false,
        };

        double width = Math.Max(400, ActualWidth - 120), height = Math.Max(300, ActualHeight - 150);
        var root = new Grid { Width = width, Height = height };
        root.Children.Add(new PixelFrame { Fill = Pixel.Brush(0x2B2A33), ShadowDepth = 4 });
        var layout = new DockPanel { Margin = new Thickness(14, 12, 18, 18) };
        root.Children.Add(layout);

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(bar, Dock.Top);
        var close = Ui.Btn("×", Close, Pixel.Brush(0xE08A74), "PhotoClose");
        close.Width = 40;
        close.Padding = new Thickness(0, 5, 0, 7);
        AutomationProperties.SetName(close, "关闭");
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        var actual = Ui.Btn("原始大小", () => SetZoom(1), id: "PhotoActual");
        actual.Margin = new Thickness(8, 0, 8, 0);
        DockPanel.SetDock(actual, Dock.Right);
        bar.Children.Add(actual);
        var fit = Ui.Btn("适合窗口", () => SetZoom(FitZoom()), id: "PhotoFit");
        DockPanel.SetDock(fit, Dock.Right);
        bar.Children.Add(fit);
        var mark = Ui.Btn("标记", () => { }, Pixel.Brush(0xE8A84A), "PhotoMark");
        mark.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(mark, Dock.Right);
        bar.Children.Add(mark);
        label = Ui.Text("", Pixel.Brush(0xFFE9C4), wrap: false);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAutomationId(label, "PhotoZoom");
        bar.Children.Add(label);
        layout.Children.Add(bar);

        // 标记工具条：圈、框、箭头，红/黄，撤销、清空，保存或取消
        var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed, LastChildFill = false };
        DockPanel.SetDock(tools, Dock.Top);
        layout.Children.Add(tools);
        layout.Children.Add(scroller);

        var annotator = new Annotator(source);
        double toCell = source.PixelWidth / naturalW / annotator.Cell;
        var kind = MarkKind.Circle;
        var color = Annotator.Red;
        Point? start = null;
        Mark? pending = null;
        var kindButtons = new Dictionary<MarkKind, Button>();
        var colorButtons = new Dictionary<Color, Button>();

        void Redraw() => marks.Source = annotator.Marks.Count == 0 && pending is null ? null : annotator.Render(pending);
        void Highlight()
        {
            foreach (var (k, b) in kindButtons) b.Background = k == kind ? Pixel.Brush(0xF7D154) : Pixel.Paper;
            // 选中的颜色保持原样，没选中的变暗
            foreach (var (c, b) in colorButtons) b.Opacity = c == color ? 1 : 0.35;
        }
        Button Tool(string text, string id, Action click, Brush? fill = null)
        {
            var b = Ui.Btn(text, click, fill, id);
            b.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(b, Dock.Left);
            tools.Children.Add(b);
            return b;
        }
        foreach (var (k, text) in new[] { (MarkKind.Circle, "圈"), (MarkKind.Box, "框"), (MarkKind.Arrow, "箭头") })
            kindButtons[k] = Tool(text, "Mark" + k, () => { kind = k; Highlight(); });
        foreach (var (c, name) in new[] { (Annotator.Red, "红"), (Annotator.Yellow, "黄") })
        {
            var b = Tool("", "MarkColor" + name, () => { color = c; Highlight(); }, new SolidColorBrush(c));
            b.Width = 34;
            AutomationProperties.SetName(b, name + "色");
            colorButtons[c] = b;
        }
        Tool("撤销一笔", "MarkUndo", () =>
        {
            if (annotator.Marks.Count > 0) annotator.Marks.RemoveAt(annotator.Marks.Count - 1);
            Redraw();
        });
        Tool("清空", "MarkClear", () => { annotator.Marks.Clear(); Redraw(); });
        var saveMarks = Ui.Btn("另存一张", () =>
        {
            if (annotator.Marks.Count == 0) { Toast("还没画标记"); return; }
            string name = PhotoStore.ImportBitmap(_store.Dir, annotator.Compose());
            marking = false;
            CloseOverlay();
            saved(name);
        }, Pixel.Brush(0xE8A84A), "MarkSave");
        DockPanel.SetDock(saveMarks, Dock.Right);
        var cancelMarks = Ui.Btn("取消", () => exitMarking(), id: "MarkCancel");
        cancelMarks.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(cancelMarks, Dock.Right);
        tools.Children.Add(saveMarks);
        tools.Children.Add(cancelMarks);

        void EnterMarking()
        {
            marking = true;
            tools.Visibility = Visibility.Visible;
            surface.Visibility = Visibility.Visible;
            mark.Visibility = Visibility.Collapsed;
            Highlight();
        }
        mark.Click += (_, _) => EnterMarking();
        exitMarking = () =>
        {
            marking = false;
            annotator.Marks.Clear();
            pending = null;
            start = null;
            Redraw();
            tools.Visibility = Visibility.Collapsed;
            surface.Visibility = Visibility.Collapsed;
            mark.Visibility = Visibility.Visible;
        };

        Point CellAt(MouseEventArgs e)
        {
            var p = e.GetPosition(surface);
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
            pending = new Mark(kind, color, from, CellAt(e));
            Redraw();
        };
        surface.MouseLeftButtonUp += (_, e) =>
        {
            if (start is not { } from) return;
            surface.ReleaseMouseCapture();
            var to = CellAt(e);
            start = null;
            pending = null;
            if ((to - from).Length >= 2) annotator.Marks.Add(new Mark(kind, color, from, to));
            Redraw();
        };

        double FitZoom()
        {
            double w = Math.Max(1, scroller.ViewportWidth > 0 ? scroller.ViewportWidth : width - 40);
            double h = Math.Max(1, scroller.ViewportHeight > 0 ? scroller.ViewportHeight : height - 90);
            return Math.Min(1, Math.Min(w / naturalW, h / naturalH));
        }
        void SetZoom(double value)
        {
            value = Math.Clamp(value, 0.1, 8);
            zoom.ScaleX = zoom.ScaleY = value;
            string caption = photo.Caption.Length > 0 ? photo.Caption + "    " : "";
            label.Text = $"{caption}{source.PixelWidth}×{source.PixelHeight}  ·  {Math.Round(value * 100)}%";
        }

        // Ctrl+滚轮缩放；不按 Ctrl 时照常滚动长图
        scroller.PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            SetZoom(zoom.ScaleX * (e.Delta > 0 ? 1.25 : 0.8));
            e.Handled = true;
        };

        SetZoom(1);
        ShowRawOverlay(root, Close, null);
        Dispatcher.BeginInvoke(() => SetZoom(FitZoom()), System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
