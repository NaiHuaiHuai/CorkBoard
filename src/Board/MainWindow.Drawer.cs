using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CorkBoard;

/// <summary>
/// 抽屉：嵌在木板左侧边框里，俯视角。关着时板面左下只露出前板和铜拉手（铜牌上写着收了几张）；
/// 拉开时整个抽屉从边框底下一格一格滑出来盖在板面上，里面躺着收好的清单。
///
/// 动效：
/// - 鼠标移到拉手上：抽屉探出一截，露出里面；移开缩回去。
/// - 拖着清单靠近：抽屉拉开一半来接；松手后纸一格一格缩小飞进去，抽屉推回去，到底时震一下。
/// - 点拉手或 Ctrl+D：整个拉出来，到头时往外多冲一点再弹回；点外面、Esc 或再点拉手就推回去。
/// - 清单全部勾完：拉手抖两下提醒。
/// </summary>
public partial class MainWindow
{
    private const double FrontWidth = 36;   // 前板 24 + 拉手 12
    private const double PeekOut = 46;      // 鼠标移上去时探出来的长度
    private const double ReceiveOut = 190;  // 拖清单过来时拉开的长度

    private readonly TranslateTransform _drawerMove = new();
    private readonly TranslateTransform _drawerShake = new();
    private Image _drawerFront = null!;
    private Button _drawerHandle = null!;
    private Border _drawerPlate = null!;
    private TextBlock _drawerCountText = null!;
    private Border _drawerInside = null!;
    // 全屏（窗口最大化）时抽屉的大小；窗口变小时整体按 FixtureScale 等比缩小
    private const double BaseDepth = 800, BaseHeight = 390;
    private readonly double _drawerDepth = BaseDepth;
    private bool _drawerOpen;
    private bool _drawerHover;
    private bool _drawerBusy;
    private bool _drawerCards; // 整个拉开以后才显示卡片，其余时候是一排文件
    private string? _drawerMark;

    private List<Sheet> DrawerSheets => Data.Drawer ??= new();
    private int DrawerCount => Data.Drawer?.Count ?? 0;

    /// <summary>抽屉关着时的位置：整个箱体藏在左边框底下，只露出前板和拉手。</summary>
    private double ClosedX => -(_drawerDepth - FrontWidth) * FixtureScale;

    private void InitDrawer()
    {
        DrawerBox.RenderTransform = new TransformGroup { Children = { _drawerMove, _drawerShake } };

        // 箱体：侧板和后板是木头，里面是深色底板
        var body = new Grid { Margin = new Thickness(0, 0, FrontWidth - 14, 0) };
        // 侧板、后板：木纹，外面一圈深色描边和投影
        body.Children.Add(new PixelFrame { Fill = Pixel.Brush(0xA0703F), ShadowDepth = 4, Speckle = true });
        // 板子顶面的高光线，看得出是一圈有厚度的木板
        body.Children.Add(new Border
        {
            Margin = new Thickness(2, 2, 2, 6),
            BorderBrush = Pixel.Brush(0xC9925A),
            BorderThickness = new Thickness(0, 2, 0, 0),
            IsHitTestVisible = false,
        });
        _drawerInside = new Border
        {
            Margin = new Thickness(18, 18, 0, 18),
            Background = Pixel.Brush(0x2E1C10),
            BorderBrush = Pixel.Brush(0x170C05),
            BorderThickness = new Thickness(6, 8, 0, 2), // 靠里和靠上的内壁影子深，显出深度
            Padding = new Thickness(12, 10, 12, 6),
        };
        // 内壁和底板之间一道亮边
        body.Children.Add(new Border
        {
            Margin = new Thickness(16, 16, 0, 16),
            BorderBrush = Pixel.Brush(0x5E3A20),
            BorderThickness = new Thickness(2),
            IsHitTestVisible = false,
        });
        body.Children.Add(_drawerInside);
        DrawerBox.Children.Add(body);

        // 前板 + 拉手：一张像素图，整块都能点
        _drawerFront = new Image { Stretch = Stretch.Fill, Width = FrontWidth };
        RenderOptions.SetBitmapScalingMode(_drawerFront, BitmapScalingMode.NearestNeighbor);
        _drawerHandle = new Button
        {
            Style = Ui.Style("BareBtn"),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Focusable = false,
        };
        // 前板上方的铜牌：大号像素字写着收了几张，不跟着抽屉缩小
        _drawerCountText = Ui.Text("0", Pixel.Ink, 24, wrap: false);
        _drawerCountText.HorizontalAlignment = HorizontalAlignment.Center;
        _drawerPlate = new Border
        {
            Background = Pixel.Brush(0xE9D9A8),
            BorderBrush = Pixel.Ink,
            BorderThickness = new Thickness(2),
            Padding = new Thickness(4, 0, 4, 2),
            MinWidth = 26,
            Child = _drawerCountText,
            IsHitTestVisible = false,
        };
        var plateLayer = new Canvas { IsHitTestVisible = false };
        plateLayer.Children.Add(_drawerPlate);
        var front = new Grid();
        front.Children.Add(_drawerFront);
        front.Children.Add(plateLayer);
        _drawerHandle.Content = front;
        AutomationProperties.SetAutomationId(_drawerHandle, "Drawer");
        AutomationProperties.SetName(_drawerHandle, L.T("抽屉"));
        _drawerHandle.Click += (_, _) => ToggleDrawer();
        DrawerBox.Children.Add(_drawerHandle);

        // 悬停看的是整个抽屉露出来的部分，而不是拉手：探出来时拉手会往右移开，
        // 如果只看拉手，鼠标一“离开”抽屉就缩回、缩回又碰到，会来回抽。
        // 探出来以后露出的部分一定盖住原来拉手的位置，鼠标始终还在抽屉上。
        DrawerBox.Cursor = Cursors.Hand;
        DrawerBox.MouseEnter += (_, _) => { if (!_drawerOpen && !_drawerBusy && !_drawerHover) SlideDrawer(ClosedX + PeekOut * FixtureScale); };
        DrawerBox.MouseLeave += (_, _) => { if (!_drawerOpen && !_drawerBusy && !_drawerHover) SlideDrawer(ClosedX, thunk: true); };
        // 探出来时点露出来的任何地方都能拉开（点在拉手上由拉手按钮处理）
        DrawerBox.MouseLeftButtonDown += (_, e) =>
        {
            if (_drawerOpen || _drawerBusy) return;
            e.Handled = true;
            ShowDrawer();
        };

        // 拉开时，点抽屉外面就推回去（这一下只用来关抽屉）
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!_drawerOpen || _drawerBusy || Overlay.Visibility == Visibility.Visible || DrawerBox.IsMouseOver) return;
            e.Handled = true;
            CloseDrawer();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (!_drawerOpen || e.Key != Key.Escape || Overlay.Visibility == Visibility.Visible) return;
            e.Handled = true;
            CloseDrawer();
        };
        SizeChanged += (_, _) => UpdateFixtureScale();
        LayoutDrawer();
    }

    /// <summary>抽屉固定为全屏时的大小，按窗口大小整体等比缩放（连同前板、里面的文件和卡片）。</summary>
    private void LayoutDrawer()
    {
        DrawerBox.Width = BaseDepth;
        DrawerBox.Height = BaseHeight;
        _drawerFront.Height = BaseHeight;
        DrawerBox.LayoutTransform = new ScaleTransform(FixtureScale, FixtureScale);
        DrawerBox.Margin = new Thickness(0, 0, 0, Ui.Snap(26 * FixtureScale));
        RefreshDrawer();
        if (!_drawerBusy)
        {
            _drawerMove.BeginAnimation(TranslateTransform.XProperty, null);
            _drawerMove.X = _drawerOpen ? 0 : ClosedX;
        }
    }

    /// <summary>重画前板（数字）和里面的清单。板面重建、换板之后调用。</summary>
    private void RefreshDrawer()
    {
        if (_drawerFront is null || double.IsNaN(DrawerBox.Height)) return;
        _drawerFront.Source = Pixel.DrawerFront((int)(DrawerBox.Height / 2), DrawerCount, _drawerHover);
        AutomationProperties.SetItemStatus(_drawerHandle, DrawerCount.ToString());
        _drawerCountText.Text = Math.Min(DrawerCount, 99).ToString();
        _drawerPlate.Background = Pixel.Brush(_drawerHover ? 0xFFE08Au : 0xE9D9A8u);
        _drawerPlate.LayoutTransform = new ScaleTransform(1 / FixtureScale, 1 / FixtureScale);
        // 铜牌压在前板（左边 24 宽的木头）上：窄就居中，宽了只往右（拉手那边）伸，
        // 不能往左伸，左边就是板子边缘，会被截掉
        _drawerPlate.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_drawerPlate, Math.Max(0, Math.Round((24 - _drawerPlate.DesiredSize.Width) / 2)));
        Canvas.SetTop(_drawerPlate, 20);
        FillDrawer();
    }

    /// <summary>一格一格滑到 to。打开时到头多冲一点再弹回；关上时到底震一下。</summary>
    private void SlideDrawer(double to, Action? then = null, bool bounce = false, bool thunk = false)
    {
        double from = _drawerMove.X;
        var anim = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.HoldEnd };
        const int steps = 6;
        for (int i = 1; i <= steps; i++)
        {
            double t = (double)i / steps;
            double ease = 1 - (1 - t) * (1 - t);
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(Ui.Snap(from + (to - from) * ease), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 30))));
        }
        if (bounce)
        {
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(to + 8 * FixtureScale, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(steps * 30 + 30))));
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(steps * 30 + 70))));
        }
        anim.Completed += (_, _) =>
        {
            if (thunk && Math.Abs(to - ClosedX) < 1) Shake(TranslateTransform.YProperty, new double[] { 2, -1, 1, 0 }, 40);
            then?.Invoke();
        };
        _drawerMove.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void Shake(DependencyProperty property, double[] steps, int ms)
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        for (int i = 0; i < steps.Length; i++)
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(steps[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * ms))));
        _drawerShake.BeginAnimation(property, anim);
    }

    /// <summary>清单全部勾完时，拉手抖两下，提醒可以收起来了。</summary>
    public void OnSheetChanged(Sheet sheet, bool wasDone)
    {
        if (wasDone || !sheet.AllDone()) return;
        if (!_drawerOpen) Shake(TranslateTransform.XProperty, new double[] { 4, 0, 4, 0, 2, 0 }, 60);
        Toast(L.T($"「{Shorten(sheet.Title, 12)}」都完成了，拖到左边的抽屉上就能收起来"));
    }

    // ---------- 拉开、推回 ----------

    private void ToggleDrawer()
    {
        if (_drawerBusy) return;
        if (_drawerOpen) CloseDrawer();
        else ShowDrawer();
    }

    /// <summary>整个拉出来。highlight 是搜索跳过来时要标出来的那张。</summary>
    private void ShowDrawer(string? highlight = null)
    {
        CancelPull(null);
        _drawerMark = highlight;
        FillDrawer();
        _drawerOpen = true;
        _drawerBusy = true;
        DrawerBox.Cursor = null;
        SlideDrawer(0, () =>
        {
            _drawerBusy = false;
            _drawerCards = true;
            FillDrawer();
            _drawerInside.UpdateLayout();
            if (_drawerInside.Child is ScrollViewer { Content: Panel cards })
                foreach (FrameworkElement card in cards.Children)
                    if (Equals(card.Tag, highlight)) card.BringIntoView();
        }, bounce: true);
    }

    private void CloseDrawer(Action? then = null)
    {
        if (!_drawerOpen) { then?.Invoke(); return; }
        _drawerOpen = false;
        _drawerBusy = true;
        _drawerMark = null;
        DrawerBox.Cursor = Cursors.Hand;
        _drawerCards = false;
        FillDrawer();
        SlideDrawer(ClosedX, () =>
        {
            _drawerBusy = false;
            FillDrawer();
            then?.Invoke();
        }, thunk: true);
    }

    /// <summary>抽屉里面：收着的清单像一张张小纸片躺着，最新收进来的在最前面（靠拉手那头）。</summary>
    private void FillDrawer()
    {
        var sheets = Data.Drawer ?? new();
        if (sheets.Count == 0)
        {
            // 和卡片一样反向放大回原尺寸，字不会跟着抽屉缩小
            var empty = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                LayoutTransform = new ScaleTransform(1 / FixtureScale, 1 / FixtureScale),
            };
            var head = Ui.Text(L.T("抽屉是空的。"), Pixel.Brush(0xFFE9C4), 24, wrap: false);
            head.HorizontalAlignment = HorizontalAlignment.Center;
            head.Margin = new Thickness(0, 0, 0, 10);
            empty.Children.Add(head);
            var tip = Ui.Text(L.T("做完的清单拖到左边这个抽屉上，\n或者右键清单选「收进抽屉」，板面就清爽了。"), Pixel.Brush(0xD9C3A0));
            tip.TextAlignment = TextAlignment.Center;
            tip.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(tip);
            _drawerInside.Child = empty;
            return;
        }
        // 只拉开一点或一半时：像文件柜，一份份竖着插好，从上往下看是一排纸边，侧面伸出索引标签；
        // 整个拉开以后才铺成能操作的卡片
        if (!_drawerCards)
        {
            _drawerInside.Child = FileStack(sheets);
            return;
        }
        // 从右往左排：最新收进来的在靠拉手那头
        var cards = new WrapPanel { FlowDirection = FlowDirection.RightToLeft };
        for (int i = 0; i < sheets.Count; i++) cards.Children.Add(DrawerCard(sheets[i], i));
        _drawerInside.Child = new ScrollViewer
        {
            Content = cards,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
            // 抽屉整体跟着窗口缩放，卡片反向放大回原尺寸：字和软件其他地方一样大、一样清楚
            LayoutTransform = new ScaleTransform(1 / FixtureScale, 1 / FixtureScale),
        };
    }

    /// <summary>
    /// 俯视的一排文件：每份是一条竖着的纸边（左边一道阴影，右边描边），
    /// 往后（左）伸出一个彩色索引标签，颜色跟清单类型一样，高低错开，像真的文件柜。最新的一份贴着拉手。
    /// </summary>
    private FrameworkElement FileStack(List<Sheet> sheets)
    {
        double height = Math.Max(120, DrawerBox.Height - 62);
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 0, 4, 0),
        };
        for (int i = sheets.Count - 1; i >= 0; i--)
        {
            var sheet = sheets[i];
            var file = new Grid { Width = 12, Margin = new Thickness(i == sheets.Count - 1 ? 0 : 3, 4, 0, 2) };
            // 索引标签：伸到纸后面（左边），高低错开
            double tabY = Ui.Snap(8 + (i * 38) % Math.Max(40, height - 60));
            file.Children.Add(new Border
            {
                Width = 16,
                Height = 30,
                Background = Pixel.KindBrush(sheet.Kind),
                BorderBrush = Pixel.Ink,
                BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-10, tabY, 0, 0),
            });
            // 纸边：阴影 + 纸 + 描边
            var edge = new Grid();
            edge.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
            edge.ColumnDefinitions.Add(new ColumnDefinition());
            edge.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
            var shade = new Border { Background = Pixel.Brush(0xB89F72) };
            var paper = new Border { Background = i == 0 ? Pixel.Brush(0xFFF8E6) : Pixel.Paper };
            var line = new Border { Background = Pixel.Ink };
            Grid.SetColumn(paper, 1);
            Grid.SetColumn(line, 2);
            edge.Children.Add(shade);
            edge.Children.Add(paper);
            edge.Children.Add(line);
            // 上下两头的描边
            var ends = new Border { BorderBrush = Pixel.Ink, BorderThickness = new Thickness(0, 2, 0, 2) };
            Grid.SetColumnSpan(ends, 3);
            edge.Children.Add(ends);
            file.Children.Insert(0, edge);
            AutomationProperties.SetName(file, sheet.Title);
            row.Children.Add(file);
        }
        return row;
    }

    private FrameworkElement DrawerCard(Sheet sheet, int index)
    {
        bool marked = sheet.Id == _drawerMark;
        // 卡片里的文字按正常方向排
        var card = new Grid { Width = 222, Margin = new Thickness(10, 0, 0, 10), Tag = sheet.Id, FlowDirection = FlowDirection.LeftToRight };
        card.Children.Add(new PixelFrame
        {
            Fill = Pixel.Paper,
            ShadowDepth = 2,
            Holes = true,
            Speckle = true,
            Outline = marked ? Pixel.Brush(0xF7D154) : Pixel.Ink,
            Lighten = marked,
        });
        var pin = Ui.Sprite(Pixel.Pin(sheet.Kind));
        pin.HorizontalAlignment = HorizontalAlignment.Center;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(0, 2, 6, 0);
        card.Children.Add(pin);

        var body = new StackPanel { Margin = new Thickness(12, 22, 16, 12) };
        // 只写清单名、完成数量和收进来的日期
        var name = Ui.Text(sheet.Title, size: 24, wrap: false);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        body.Children.Add(name);
        int done = sheet.Items.Count(i => i.State != ItemState.Open);
        var info = new DockPanel { Margin = new Thickness(0, 6, 0, 10), LastChildFill = false };
        var count = Ui.Text(L.T($"{done}/{sheet.Items.Count} 完成"), done == sheet.Items.Count && done > 0 ? Pixel.Green : Pixel.Muted, wrap: false);
        DockPanel.SetDock(count, Dock.Left);
        info.Children.Add(count);
        var date = Ui.Text(L.T($"收于 {sheet.StoredAt:MM-dd}"), Pixel.Muted, wrap: false);
        DockPanel.SetDock(date, Dock.Right);
        info.Children.Add(date);
        body.Children.Add(info);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Ui.Btn(L.T("拿出来"), () => CloseDrawer(() => TakeOut(sheet)), Accent, $"DrawerTake{index}"));
        var remove = Ui.Btn(L.T("删除"), () =>
        {
            ShowConfirm(L.T("把这张清单彻底删掉？"), L.T($"「{Shorten(sheet.Title, 30)}」删除后不能撤销（每天的自动备份里还有）。"), L.T("删除"), () =>
            {
                DrawerSheets.Remove(sheet);
                if (DrawerSheets.Count == 0) Data.Drawer = null;
                Save();
                RefreshDrawer();
                Toast(L.T("删掉了"));
            }, () => { });
        }, id: $"DrawerDelete{index}");
        remove.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(remove);
        body.Children.Add(buttons);
        card.Children.Add(body);
        return card;
    }

    /// <summary>从抽屉里拿回板上，放回收进去之前的位置。</summary>
    private void TakeOut(Sheet sheet)
    {
        DrawerSheets.Remove(sheet);
        if (DrawerSheets.Count == 0) Data.Drawer = null;
        sheet.StoredAt = null;
        Data.Sheets.Add(sheet);
        Save();
        Rebuild();
        RevealWhere<SheetView>(v => v.Sheet.Id == sheet.Id);
        Toast(L.T($"「{Shorten(sheet.Title, 12)}」拿回板上了"));
    }

    // ---------- 拖清单进抽屉 ----------

    /// <summary>拖动清单时，鼠标是否在抽屉露出来的那一截上（往左边甩过去也算）。</summary>
    private bool OverDrawer()
    {
        if (_drawerOpen) return false;
        var p = Mouse.GetPosition(BoardHost);
        double k = FixtureScale;
        double visible = _drawerDepth * k + _drawerMove.X;
        double height = BaseHeight * k;
        double top = BoardHost.ActualHeight - DrawerBox.Margin.Bottom - height;
        return p.X <= Math.Max(visible, (FrontWidth + PeekOut) * k) + 24 && p.Y >= top - 16 && p.Y <= top + height + 16;
    }

    /// <summary>拖着清单靠近：抽屉拉开一半等着，前板亮起来；离开就推回去。</summary>
    private void DrawerHover(bool over, IEnumerable<FrameworkElement> dragged)
    {
        foreach (var view in dragged) view.Opacity = over ? 0.55 : 1;
        if (over == _drawerHover) return;
        _drawerHover = over;
        RefreshDrawer();
        if (_drawerBusy) return;
        SlideDrawer(over ? ClosedX + ReceiveOut * FixtureScale : ClosedX, thunk: !over);
    }

    /// <summary>把一组清单收进抽屉：抽屉拉开一半，纸一格一格缩小飞进去，推回去震一下，铜牌上的数字加一。可以撤销。</summary>
    private void StoreSheets(List<SheetView> views)
    {
        if (views.Count == 0) return;
        if (_drawerOpen)
        {
            _drawerOpen = false;
            _drawerMark = null;
            _drawerCards = false;
            DrawerBox.Cursor = Cursors.Hand;
        }

        // 先拍下每张清单的样子和位置，用来做飞进去的动画
        var flights = new List<(Image Image, Point From, Size Size)>();
        foreach (var view in views)
        {
            if (DropEffect.Capture(view) is not { } shot) continue;
            var from = view.TranslatePoint(new Point(0, 0), TapeLayer);
            flights.Add((new Image { Source = shot.Image, Width = view.ActualWidth, Height = view.ActualHeight, Stretch = Stretch.Fill }, from, new Size(view.ActualWidth, view.ActualHeight)));
        }

        // sheet.X/Y 保持收进去之前在板上的位置（拖进来时调用方已经还原），拿出来时放回原处
        var sheets = views.Select(v => v.Sheet).ToList();
        var positions = sheets.Select(s => Data.Sheets.IndexOf(s)).ToList();
        var now = DateTime.Now;
        foreach (var sheet in sheets)
        {
            Data.Sheets.Remove(sheet);
            sheet.StoredAt = now;
            DrawerSheets.Insert(0, sheet);
        }
        Save();
        _drawerBusy = true;
        _drawerHover = true;
        Rebuild();

        void Finish()
        {
            _drawerHover = false;
            RefreshDrawer();
            SlideDrawer(ClosedX, () => _drawerBusy = false, thunk: true);
        }

        // 抽屉拉开一半（拖过来时已经开着），纸再飞进去
        void Fly()
        {
            // 落点：露出来的那一截抽屉里面的中间
            // 露出来的长度换算回抽屉自己的（缩放前的）坐标
            double visible = (_drawerDepth * FixtureScale + _drawerMove.X) / FixtureScale;
            double inside = Math.Max(40, visible - FrontWidth);
            var slot = DrawerBox.TranslatePoint(new Point(_drawerDepth - FrontWidth - inside / 2, DrawerBox.Height / 2), TapeLayer);
            int landed = 0;
            foreach (var (image, from, size) in flights)
            {
                TapeLayer.Children.Add(image);
                Canvas.SetLeft(image, 0);
                Canvas.SetTop(image, 0);
                var scale = new ScaleTransform(1, 1);
                var move = new TranslateTransform(from.X, from.Y);
                image.RenderTransform = new TransformGroup { Children = { scale, move } };

                var sx = new DoubleAnimationUsingKeyFrames();
                var mx = new DoubleAnimationUsingKeyFrames();
                var my = new DoubleAnimationUsingKeyFrames();
                const int steps = 8;
                for (int i = 0; i <= steps; i++)
                {
                    double t = (double)i / steps;
                    double ease = t * t;                  // 越来越快地落进去
                    double s = 1 - 0.8 * ease;
                    double cx = from.X + size.Width / 2 + (slot.X - from.X - size.Width / 2) * ease;
                    double cy = from.Y + size.Height / 2 + (slot.Y - from.Y - size.Height / 2) * ease - Math.Sin(t * Math.PI) * 30;
                    var at = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 38));
                    sx.KeyFrames.Add(new DiscreteDoubleKeyFrame(s, at));
                    mx.KeyFrames.Add(new DiscreteDoubleKeyFrame(Math.Round(cx - size.Width * s / 2), at));
                    my.KeyFrames.Add(new DiscreteDoubleKeyFrame(Math.Round(cy - size.Height * s / 2), at));
                }
                sx.Completed += (_, _) =>
                {
                    TapeLayer.Children.Remove(image);
                    if (++landed == flights.Count) Finish();
                };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, sx);
                move.BeginAnimation(TranslateTransform.XProperty, mx);
                move.BeginAnimation(TranslateTransform.YProperty, my);
            }
            if (flights.Count == 0) Finish();
        }

        if (_drawerMove.X >= ClosedX + ReceiveOut * FixtureScale - 1 && _drawerMove.X < -1) Fly();
        else SlideDrawer(ClosedX + ReceiveOut * FixtureScale, Fly);

        string what = sheets.Count == 1 ? L.T($"「{Shorten(sheets[0].Title, 12)}」") : L.T($"{sheets.Count} 张清单");
        Toast(L.T($"{what}收进抽屉了"), () =>
        {
            for (int i = sheets.Count - 1; i >= 0; i--)
            {
                DrawerSheets.Remove(sheets[i]);
                sheets[i].StoredAt = null;
                Data.Sheets.Insert(Math.Clamp(positions[i], 0, Data.Sheets.Count), sheets[i]);
            }
            if (DrawerSheets.Count == 0) Data.Drawer = null;
            Save();
            Rebuild();
            Toast(L.T("拿回板上了"));
        });
    }
}
