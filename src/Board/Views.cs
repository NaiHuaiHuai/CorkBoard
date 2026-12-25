using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CorkBoard;

/// <summary>代码里拼界面用的小工具。</summary>
public static class Ui
{
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    public static TextBlock Text(string text, Brush? color = null, double size = 16, bool wrap = true) => new()
    {
        Text = text,
        Foreground = color ?? Pixel.Ink,
        FontSize = size,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
    };

    public static Button Btn(string text, Action onClick, Brush? fill = null, string? id = null)
    {
        var b = new Button { Style = Style("PixelBtn"), Content = text };
        if (fill is not null) b.Background = fill;
        if (id is not null) AutomationProperties.SetAutomationId(b, id);
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Button Bare(string text, string name, Action onClick)
    {
        var b = new Button { Style = Style("BareBtn"), Content = text, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Image Sprite(BitmapSource source)
    {
        var image = new Image
        {
            Source = source,
            Width = source.PixelWidth * Pixel.U,
            Height = source.PixelHeight * Pixel.U,
            Stretch = Stretch.Fill,
            SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        return image;
    }

    /// <summary>小色块标签，例如 BUG、灵感、高优先级。</summary>
    public static Border Chip(string text, Brush fill, Brush? fore = null) => new()
    {
        Background = fill,
        Padding = new Thickness(6, 1, 6, 3),
        Margin = new Thickness(0, 0, 4, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = Text(text, fore ?? Pixel.Paper, wrap: false),
    };

    /// <summary>报错和代码：放进一块深色小终端，点一下复制。</summary>
    public static FrameworkElement CodeBlock(string code, Action<string>? onCopied = null)
    {
        var border = new Border
        {
            Background = Pixel.Term,
            Padding = new Thickness(8, 6, 8, 8),
            Margin = new Thickness(0, 4, 0, 2),
            Cursor = onCopied is null ? null : Cursors.Hand,
            Child = Text(code, Pixel.TermText),
        };
        if (onCopied is not null)
        {
            border.MouseLeftButtonDown += (_, e) =>
            {
                try
                {
                    Clipboard.SetText(code);
                    onCopied(L.T("代码已复制"));
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    onCopied(L.T("剪贴板被占用，请再试一次"));
                }
                e.Handled = true;
            };
        }
        return border;
    }

    public static TextBox Input(string text = "", bool multiline = false)
    {
        var box = new TextBox { Style = Style("PixelInput"), Text = text, TextWrapping = TextWrapping.Wrap };
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.AcceptsTab = true;
        }
        return box;
    }

    /// <summary>有浅底的输入框，用在设置和整理面板里。</summary>
    public static Border InputField(TextBox box, double minHeight = 0)
    {
        box.Background = Brushes.Transparent;
        box.MinHeight = minHeight;
        return new Border
        {
            Background = Pixel.Brush(0xFFF8E6),
            BorderBrush = Pixel.Ink,
            BorderThickness = new Thickness(2),
            Padding = new Thickness(8, 6, 8, 6),
            Child = box,
        };
    }

    /// <summary>
    /// 拖动。对齐到像素格，所以怎么拖都不会发虚。移动不足几个单位算点击，不算拖动。
    /// moved 和 done 里的坐标是鼠标在板面上的位置，用来判断有没有拖到夹子上。
    /// </summary>
    public static void MakeDraggable(FrameworkElement handle, FrameworkElement target, Canvas canvas,
        Action<double, double, Point> done, Action<Point>? moved = null, Action? clicked = null, Action? cancelled = null,
        Action? started = null)
    {
        const double threshold = 4;
        Point start = default;
        double ox = 0, oy = 0;
        bool pressed = false, dragging = false;

        handle.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 1 || IsInteractive(e.OriginalSource as DependencyObject, handle)) return;
            start = e.GetPosition(canvas);
            ox = Canvas.GetLeft(target);
            oy = Canvas.GetTop(target);
            pressed = true;
            dragging = false;
            handle.CaptureMouse();
        };
        handle.MouseMove += (_, e) =>
        {
            if (!pressed) return;
            var p = e.GetPosition(canvas);
            if (!dragging && Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y) < threshold) return;
            if (!dragging) started?.Invoke();
            dragging = true;
            Canvas.SetLeft(target, Snap(ox + p.X - start.X));
            Canvas.SetTop(target, Snap(oy + p.Y - start.Y));
            moved?.Invoke(p);
        };
        handle.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            bool wasDragging = dragging;
            pressed = dragging = false;
            var p = e.GetPosition(canvas);
            handle.ReleaseMouseCapture();
            if (wasDragging) done(Canvas.GetLeft(target), Canvas.GetTop(target), p);
            else clicked?.Invoke();
        };
        handle.LostMouseCapture += (_, _) =>
        {
            // 拖动途中被系统抢走鼠标（比如切窗口）：放回原处
            if (!pressed) return;
            bool wasDragging = dragging;
            pressed = dragging = false;
            if (!wasDragging) return;
            Canvas.SetLeft(target, ox);
            Canvas.SetTop(target, oy);
            cancelled?.Invoke();
        };
    }

    /// <summary>便签和清单的右键菜单。</summary>
    public static ContextMenu DeleteMenu(Action onDelete)
    {
        var item = new MenuItem { Style = Style("PixelMenuItem"), Header = L.T("删除") };
        AutomationProperties.SetAutomationId(item, "MenuDelete");
        item.Click += (_, _) => onDelete();
        var menu = new ContextMenu { Style = Style("PixelMenu") };
        menu.Items.Add(item);
        return menu;
    }

    public static double Snap(double v) => Math.Round(v / Pixel.U) * Pixel.U;

    private static bool IsInteractive(DependencyObject? d, DependencyObject stop)
    {
        while (d is not null && d != stop)
        {
            if (d is ButtonBase or TextBoxBase) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }
}

/// <summary>待整理的便签。双击编辑，右键删除，按住图钉拖线连接。</summary>
public sealed class NoteView : Grid, ILinkableNode
{
    public const double ViewWidth = 188;
    public Note Note { get; }

    public string NodeId => Note.Id;
    public string NodeKind => "note";
    public FrameworkElement PinHandle => _pin;

    private readonly StackPanel _body = new() { Margin = new Thickness(14, 24, 18, 20) };
    private readonly MainWindow _board;
    private readonly PixelFrame _frame;
    private readonly Image _pin;

    public NoteView(Note note, MainWindow board)
    {
        Note = note;
        _board = board;
        Width = ViewWidth;
        MinHeight = 168;
        Background = Brushes.Transparent;

        _frame = new PixelFrame
        {
            Fill = Pixel.NoteColors[Math.Clamp(note.Color, 0, Pixel.NoteColors.Length - 1)],
            ShadowDepth = 2,
            DogEar = 6,
            Band = 6,
            Speckle = true,
        };
        Children.Add(_frame);
        _pin = Ui.Sprite(Pixel.Pin(note.Color % 2 == 0 ? "bug" : "todo"));
        _pin.HorizontalAlignment = HorizontalAlignment.Center;
        _pin.VerticalAlignment = VerticalAlignment.Top;
        _pin.Margin = new Thickness(0, 2, 4, 0);
        _pin.RenderTransform = new TranslateTransform();
        Children.Add(_pin);
        Children.Add(_body);

        ContextMenu = Ui.DeleteMenu(() => board.DeleteNote(note, this));

        MouseLeftButtonDown += (_, e) =>
        {
            board.BringToFront(this);
            if (e.ClickCount == 2) { BeginEdit(); e.Handled = true; }
        };
        ShowText();
    }

    public Point PinAnchorIn(Canvas canvas) => LinkGeometry.PinCenter(_pin, canvas);

    public void SetLinkHighlight(bool target, bool inChain)
    {
        _frame.Lighten = target || inChain;
        _frame.Outline = target ? Pixel.Brush(0xC83E32) : inChain ? Pixel.Brush(0xE8A84A) : Pixel.Ink;
        ((TranslateTransform)_pin.RenderTransform).Y = target ? -3 : 0;
    }

    private void ShowText()
    {
        _body.Children.Clear();
        var text = Ui.Text(Note.Text);
        text.MaxHeight = 240;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        _body.Children.Add(text);
        var when = Ui.Text(L.Stamp(Note.CreatedAt), Pixel.Muted, wrap: false);
        when.Margin = new Thickness(0, 6, 0, 0);
        _body.Children.Add(when);
    }

    private void BeginEdit()
    {
        _body.Children.Clear();
        var box = Ui.Input(Note.Text, multiline: true);
        box.MinHeight = 100;
        _body.Children.Add(box);
        box.Focus();
        box.CaretIndex = box.Text.Length;

        bool finished = false;
        void Finish(bool save)
        {
            if (finished) return;
            finished = true;
            string value = box.Text.Trim();
            if (save && value.Length > 0 && value != Note.Text)
            {
                Note.Text = value;
                _board.Save();
            }
            ShowText();
        }
        box.LostKeyboardFocus += (_, _) => Finish(true);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { Finish(true); e.Handled = true; }
        };
    }
}

/// <summary>整理好的清单。条目可以勾选、划掉、编辑、添加，按住图钉拖线连接。</summary>
public sealed class SheetView : Grid, ILinkableNode
{
    public const double ViewWidth = 344;
    public Sheet Sheet { get; }

    public string NodeId => Sheet.Id;
    public string NodeKind => "sheet";
    public FrameworkElement PinHandle => _pin;

    /// <summary>拖动抓手：清单的顶部。</summary>
    public FrameworkElement Handle { get; }

    private readonly MainWindow _board;
    private readonly PixelFrame _frame;
    private readonly Image _pin;
    private readonly StackPanel _items = new();

    /// <summary>拉胶带经过时亮起来，表示选中了。</summary>
    public void SetHighlight(bool on)
    {
        _frame.Lighten = on;
        _frame.Outline = on ? HighlightOutline : Pixel.Ink;
    }

    public Point PinAnchorIn(Canvas canvas) => LinkGeometry.PinCenter(_pin, canvas);

    public void SetLinkHighlight(bool target, bool inChain)
    {
        _frame.Lighten = target || inChain;
        _frame.Outline = target ? Pixel.Brush(0xC83E32) : inChain ? Pixel.Brush(0xE8A84A) : Pixel.Ink;
        ((TranslateTransform)_pin.RenderTransform).Y = target ? -3 : 0;
    }

    private static readonly System.Windows.Media.Brush HighlightOutline = Pixel.Brush(0x3D8FC4);
    private readonly TextBlock _count = Ui.Text("", Pixel.Muted, wrap: false);
    private readonly TextBlock _title;
    private readonly StackPanel _head;

    public SheetView(Sheet sheet, MainWindow board)
    {
        Sheet = sheet;
        _board = board;
        Width = ViewWidth;
        Background = Brushes.Transparent;

        _frame = new PixelFrame { Fill = Pixel.Paper, ShadowDepth = 3, Holes = true, Speckle = true };
        Children.Add(_frame);

        var content = new StackPanel { Margin = new Thickness(16, 24, 24, 20) };
        Children.Add(content);

        _pin = Ui.Sprite(Pixel.Pin(sheet.Kind));
        _pin.HorizontalAlignment = HorizontalAlignment.Center;
        _pin.VerticalAlignment = VerticalAlignment.Top;
        _pin.Margin = new Thickness(0, 2, 6, 0);
        _pin.RenderTransform = new TranslateTransform();
        Children.Add(_pin);

        // 头部：类型标签、标题、进度、删除
        var headGrid = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition());
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Handle = headGrid;

        var icon = Ui.Sprite(Pixel.KindIcon(sheet.Kind));
        icon.Margin = new Thickness(0, 6, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        headGrid.Children.Add(icon);

        _head = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_head, 1);
        _title = Ui.Text(sheet.Title, size: 24);
        _title.Cursor = Cursors.SizeAll;
        _head.Children.Add(_title);
        headGrid.Children.Add(_head);

        _count.Margin = new Thickness(8, 8, 0, 0);
        _count.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(_count, 2);
        headGrid.Children.Add(_count);

        ContextMenu = Ui.DeleteMenu(() => board.DeleteSheet(sheet, this));

        headGrid.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { BeginEditTitle(); e.Handled = true; }
        };
        MouseLeftButtonDown += (_, _) => board.BringToFront(this);

        content.Children.Add(headGrid);
        content.Children.Add(new Border
        {
            Height = 2,
            Background = Pixel.KindBrush(sheet.Kind),
            Margin = new Thickness(0, 6, 0, 8),
        });
        content.Children.Add(_items);
        content.Children.Add(BuildAddRow());

        RefreshItems();
    }

    private void BeginEditTitle()
    {
        var box = Ui.Input(Sheet.Title);
        box.FontSize = 24;
        int index = _head.Children.IndexOf(_title);
        _title.Visibility = Visibility.Collapsed;
        _head.Children.Insert(index, box);
        box.Focus();
        box.SelectAll();

        bool finished = false;
        void Finish(bool save)
        {
            if (finished) return;
            finished = true;
            string value = box.Text.Trim();
            if (save && value.Length > 0 && value != Sheet.Title)
            {
                Sheet.Title = value;
                _title.Text = value;
                _board.Save();
            }
            _head.Children.Remove(box);
            _title.Visibility = Visibility.Visible;
        }
        box.LostKeyboardFocus += (_, _) => Finish(true);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        };
    }

    private FrameworkElement BuildAddRow()
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        var hint = Ui.Text(L.T("+ 添加一条"), Pixel.Muted, wrap: false);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(0);
        var box = Ui.Input();
        AutomationProperties.SetName(box, L.T("添加一条"));
        AutomationProperties.SetAutomationId(box, "AddItem");
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            string value = box.Text.Trim();
            if (value.Length > 0)
            {
                // 分了段的清单：新加的一条归到最后那一段
                Sheet.Items.Add(new Item { Text = value, Section = Sheet.Items.LastOrDefault()?.Section });
                box.Clear();
                _board.Save();
                RefreshItems();
            }
            e.Handled = true;
        };
        grid.Children.Add(hint);
        grid.Children.Add(box);
        return grid;
    }

    public void RefreshItems()
    {
        _items.Children.Clear();
        // 分了段的清单：每段前面放一个大标题
        string? section = null;
        foreach (var item in Sheet.Items)
        {
            if (item.Section is { Length: > 0 } s && s != section) _items.Children.Add(BuildSectionHeader(s));
            section = item.Section;
            _items.Children.Add(BuildRow(item));
        }
        int done = Sheet.Items.Count(i => i.State != ItemState.Open);
        _count.Text = $"{done}/{Sheet.Items.Count}";
    }

    /// <summary>段落大标题：左边一道清单类型颜色的竖条 + 大字。双击改名（这一段的条目都跟着改）。</summary>
    private FrameworkElement BuildSectionHeader(string name)
    {
        bool first = _items.Children.Count == 0;
        var row = new DockPanel { Margin = new Thickness(0, first ? 2 : 10, 0, 8), Background = Brushes.Transparent };
        var bar = new Border { Width = 6, Background = Pixel.KindBrush(Sheet.Kind), Margin = new Thickness(0, 4, 10, 4) };
        DockPanel.SetDock(bar, Dock.Left);
        row.Children.Add(bar);
        var text = Ui.Text(name, size: 24);
        AutomationProperties.SetAutomationId(text, "SheetSection");
        row.Children.Add(text);
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            var box = Ui.Input(name);
            box.FontSize = 24;
            box.AcceptsReturn = false;
            row.Children.Remove(text);
            row.Children.Add(box);
            box.Focus();
            box.SelectAll();
            bool done = false;
            void Finish(bool save)
            {
                if (done) return;
                done = true;
                string value = box.Text.Trim();
                if (save && value.Length > 0 && value != name)
                {
                    foreach (var item in Sheet.Items.Where(i => i.Section == name)) item.Section = value;
                    _board.Save();
                }
                RefreshItems();
            }
            box.LostKeyboardFocus += (_, _) => Finish(true);
            box.PreviewKeyDown += (_, ke) =>
            {
                if (ke.Key == Key.Enter) { Finish(true); ke.Handled = true; }
                else if (ke.Key == Key.Escape) { Finish(false); ke.Handled = true; }
            };
        };
        return row;
    }

    private FrameworkElement BuildRow(Item item)
    {
        var row = new Grid { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });

        // 勾选框：未完成 ⇄ 完成；已划掉的再点一下恢复
        var check = new Button
        {
            Style = Ui.Style("BareBtn"),
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 1, 0, 0),
            Content = Ui.Sprite(item.State switch
            {
                ItemState.Done => Pixel.CheckDone,
                ItemState.Struck => Pixel.CheckStruck,
                _ => Pixel.CheckEmpty,
            }),
        };
        AutomationProperties.SetName(check, L.T($"勾选：{item.Text}"));
        AutomationProperties.SetItemStatus(check, item.State.ToString());
        check.Click += (_, _) =>
        {
            bool wasDone = Sheet.AllDone();
            item.State = item.State == ItemState.Open ? ItemState.Done : ItemState.Open;
            _board.Save();
            RefreshItems();
            _board.OnSheetChanged(Sheet, wasDone);
        };
        row.Children.Add(check);

        var body = new StackPanel();
        Grid.SetColumn(body, 1);
        row.Children.Add(body);
        FillBody(body, item);

        // 划掉按钮：悬停才出现，不干扰阅读
        var strike = Ui.Bare(item.State == ItemState.Struck ? L.T("复") : L.T("划"),
            item.State == ItemState.Struck ? L.T($"恢复：{item.Text}") : L.T($"划掉：{item.Text}"), () =>
            {
                bool wasDone = Sheet.AllDone();
                item.State = item.State == ItemState.Struck ? ItemState.Open : ItemState.Struck;
                _board.Save();
                RefreshItems();
                _board.OnSheetChanged(Sheet, wasDone);
            });
        // 英文没有单字可用，换成像素小图标：带删除线的 S、往回的箭头
        if (L.IsEnglish) strike.Content = Ui.Sprite(item.State == ItemState.Struck ? RestoreIcon : StrikeIcon);
        strike.Opacity = 0;
        Grid.SetColumn(strike, 2);
        row.Children.Add(strike);
        row.MouseEnter += (_, _) => strike.Opacity = 1;
        row.MouseLeave += (_, _) => strike.Opacity = 0;

        return row;
    }

    private static readonly BitmapSource StrikeIcon = Pixel.Sprite(
        "..oooo..",
        ".oo..oo.",
        ".oo.....",
        "oooooooo",
        ".....oo.",
        ".oo..oo.",
        "..oooo..",
        "........");

    private static readonly BitmapSource RestoreIcon = Pixel.Sprite(
        "..o.....",
        ".oo.....",
        "oooooo..",
        ".oo...o.",
        "..o....o",
        ".......o",
        "......o.",
        "..oooo..");

    private void FillBody(StackPanel body, Item item)
    {
        body.Children.Clear();
        bool closed = item.State != ItemState.Open;

        var text = Ui.Text(item.Text, closed ? Pixel.Muted : Pixel.Ink);
        if (item.State == ItemState.Struck) text.TextDecorations = TextDecorations.Strikethrough;
        text.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { BeginEdit(body, item); e.Handled = true; }
        };
        body.Children.Add(text);

        // 标签行：优先级、项目、完成状态
        var chips = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        if (item.State == ItemState.Done)
            chips.Children.Add(Ui.Chip(Pixel.DoneLabel(Sheet.Kind), Pixel.Green));
        if (item.Priority == "high" && !closed)
            chips.Children.Add(Ui.Chip(L.T("高优先级"), Pixel.Red));
        if (item.Priority == "low" && !closed)
            chips.Children.Add(Ui.Chip(L.T("不急"), Pixel.Muted));
        if (item.Project.Length > 0)
            chips.Children.Add(Ui.Chip(item.Project, Pixel.Brush(0xDCCBA8), Pixel.Ink));
        if (chips.Children.Count > 0) body.Children.Add(chips);

        if (!closed && item.Detail.Length > 0)
        {
            var detail = Ui.Text(item.Detail, Pixel.Muted);
            detail.Margin = new Thickness(0, 2, 0, 0);
            body.Children.Add(detail);
        }
        if (!closed && item.Code.Length > 0)
            body.Children.Add(Ui.CodeBlock(item.Code, _board.Toast));
    }

    /// <summary>双击编辑一条；清空后回车就删除这一条。</summary>
    private void BeginEdit(StackPanel body, Item item)
    {
        body.Children.Clear();
        var box = Ui.Input(item.Text);
        body.Children.Add(box);
        box.Focus();
        box.CaretIndex = box.Text.Length;

        bool finished = false;
        void Finish(bool save)
        {
            if (finished) return;
            finished = true;
            string value = box.Text.Trim();
            if (save && value.Length == 0)
            {
                Sheet.Items.Remove(item);
                _board.Save();
                _board.Dispatcher.BeginInvoke(RefreshItems);
                return;
            }
            if (save && value != item.Text)
            {
                item.Text = value;
                _board.Save();
            }
            _board.Dispatcher.BeginInvoke(RefreshItems);
        }
        box.LostKeyboardFocus += (_, _) => Finish(true);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        };
    }
}
