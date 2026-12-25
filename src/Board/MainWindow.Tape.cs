using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CorkBoard;

/// <summary>
/// 透明胶带：从左下角的胶带座里拉出胶带，依次经过两张清单后松手，就把它们粘在一起。
/// 粘在一起的清单整组移动；右键胶带可以撕下来。
/// </summary>
public partial class MainWindow
{
    /// <summary>胶带从切割齿出来的位置（胶带座图片上的坐标）。</summary>
    // 胶带座图里锯齿刀的正中（图 28×56 像素、显示 56×112，刀口在第 3 行）
    private static readonly Point TapeExit = new(28, 6);
    private const double TapeGap = 4;
    private const int TapeFrameMs = 35;

    private readonly Dictionary<string, TapeView> _tapeViews = new();
    private readonly List<SheetView> _picked = new();
    private TapeStrip? _strip;
    private bool _pulling;
    private int _spinFrame;

    private IReadOnlyList<Tape> Tapes => (IReadOnlyList<Tape>?)Data.Tapes ?? Array.Empty<Tape>();

    private void AddTape(Tape tape) => (Data.Tapes ??= new()).Add(tape);

    private void RemoveTape(Tape tape)
    {
        Data.Tapes?.Remove(tape);
        // 一段都不剩时恢复成“没有这个字段”，数据文件也就和用胶带之前一样
        if (Data.Tapes is { Count: 0 }) Data.Tapes = null;
    }

    private void InitTape()
    {
        Dispenser.Source = Pixel.Dispenser(0);
        Dispenser.RenderTransform = new TranslateTransform();
        // 点一下胶带座开始；贴胶带期间的点击、移动、右键都在窗口这一层先拦下来处理
        Dispenser.MouseLeftButtonDown += (_, e) =>
        {
            if (Overlay.Visibility == Visibility.Visible || _pulling) return;
            e.Handled = true;
            StartTapeMode(e.GetPosition(TapeLayer));
        };
        PreviewMouseMove += TapeMouseMove;
        PreviewMouseLeftButtonDown += TapeMouseClick;
        PreviewMouseRightButtonDown += (_, e) =>
        {
            if (!_pulling) return;
            e.Handled = true;
            CancelPull(L.T("胶带缩回去了"));
        };
        PreviewKeyDown += (_, e) =>
        {
            if (!_pulling || e.Key != Key.Escape) return;
            e.Handled = true;
            CancelPull(L.T("胶带缩回去了"));
        };
    }

    // ---------- 分组 ----------

    /// <summary>和这张清单粘在一起的所有清单（含自己）。</summary>
    private HashSet<string> GroupOf(string sheetId)
    {
        var group = new HashSet<string> { sheetId };
        var queue = new Queue<string>(group);
        while (queue.Count > 0)
        {
            string id = queue.Dequeue();
            foreach (var t in Tapes)
            {
                string? other = t.A == id ? t.B : t.B == id ? t.A : null;
                if (other is not null && group.Add(other)) queue.Enqueue(other);
            }
        }
        return group;
    }

    private SheetView? SheetViewOf(string id) => BoardCanvas.Children.OfType<SheetView>().FirstOrDefault(v => v.Sheet.Id == id);

    private List<SheetView> GroupViews(string sheetId)
    {
        var ids = GroupOf(sheetId);
        return BoardCanvas.Children.OfType<SheetView>().Where(v => ids.Contains(v.Sheet.Id)).ToList();
    }

    private static Rect RectOf(FrameworkElement view) =>
        new(Canvas.GetLeft(view), Canvas.GetTop(view), view.ActualWidth > 0 ? view.ActualWidth : view.Width, HeightOf(view));

    /// <summary>板面上加一张清单：粘在一起的会整组拖动。</summary>
    private void AddSheet(Sheet sheet)
    {
        var view = new SheetView(sheet, this);
        Place(view, sheet.X, sheet.Y);
        BindNodeLinks(view, view);
        view.SizeChanged += (_, _) => PositionTapes();
        // 右键菜单：粘着胶带时多一项“撕下胶带”
        if (view.ContextMenu is { } menu)
        {
            menu.Opened += (_, _) =>
            {
                foreach (var old in menu.Items.OfType<MenuItem>().Where(m => Equals(m.Tag, "tape") || Equals(m.Tag, "drawer")).ToList()) menu.Items.Remove(old);
                var group = GroupViews(sheet.Id);
                var store = MenuEntry(group.Count > 1 ? L.T($"收进抽屉（连同粘着的 {group.Count - 1} 张）") : L.T("收进抽屉"), "SheetToDrawer", () => StoreSheets(GroupViews(sheet.Id)));
                store.Tag = "drawer";
                menu.Items.Insert(0, store);
                var mine = Tapes.Where(t => t.A == sheet.Id || t.B == sheet.Id).ToList();
                if (mine.Count == 0) return;
                var tear = MenuEntry(mine.Count > 1 ? L.T($"撕下胶带（{mine.Count} 段）") : L.T("撕下胶带"), "TapeTear", () =>
                {
                    foreach (var t in mine) TearTape(t);
                });
                tear.Tag = "tape";
                menu.Items.Insert(0, tear);
            };
        }
        view.MouseLeftButtonDown += (_, _) =>
        {
            foreach (var member in GroupViews(sheet.Id)) BringToFront(member);
        };

        var followers = new List<(SheetView View, double X, double Y)>();
        double startX = 0, startY = 0;
        Ui.MakeDraggable(view.Handle, view, BoardCanvas,
            started: () =>
            {
                startX = Canvas.GetLeft(view);
                startY = Canvas.GetTop(view);
                followers.Clear();
                foreach (var member in GroupViews(sheet.Id).Where(v => v != view))
                    followers.Add((member, Canvas.GetLeft(member), Canvas.GetTop(member)));
            },
            moved: _ =>
            {
                double dx = Canvas.GetLeft(view) - startX, dy = Canvas.GetTop(view) - startY;
                foreach (var (member, x, y) in followers)
                {
                    Canvas.SetLeft(member, x + dx);
                    Canvas.SetTop(member, y + dy);
                }
                PositionTapes();
                PositionLinks();
                DrawerHover(OverDrawer(), followers.Select(f => (FrameworkElement)f.View).Append(view));
            },
            done: (x, y, _) =>
            {
                if (OverDrawer())
                {
                    // 拖到抽屉上松手：整组收进去，记住的是拖动之前的位置
                    sheet.X = startX;
                    sheet.Y = startY;
                    foreach (var (member, mx, my) in followers)
                    {
                        member.Sheet.X = mx;
                        member.Sheet.Y = my;
                    }
                    var group = followers.Select(f => f.View).Prepend(view).ToList();
                    followers.Clear();
                    StoreSheets(group);
                    return;
                }
                DrawerHover(false, followers.Select(f => (FrameworkElement)f.View).Append(view));
                (sheet.X, sheet.Y) = BoardPlacement.SafeCoords(x, y);
                foreach (var (member, _, _) in followers)
                {
                    (member.Sheet.X, member.Sheet.Y) = BoardPlacement.SafeCoords(Canvas.GetLeft(member), Canvas.GetTop(member));
                }
                followers.Clear();
                SaveMoved();
            },
            cancelled: () =>
            {
                DrawerHover(false, followers.Select(f => (FrameworkElement)f.View).Append(view));
                foreach (var (member, x, y) in followers)
                {
                    Canvas.SetLeft(member, x);
                    Canvas.SetTop(member, y);
                }
                followers.Clear();
                PositionTapes();
                PositionLinks();
            });
    }

    // ---------- 板上的胶带 ----------

    /// <summary>重建板面后调用：清掉指向已不存在清单的胶带，再把胶带贴回去。</summary>
    private void BuildTapes()
    {
        _tapeViews.Clear();
        // 收进抽屉的清单，胶带留着：一起拿出来时还粘着
        var ids = Data.Sheets.Concat(Data.Drawer ?? new()).Select(s => s.Id).ToHashSet();
        foreach (var dead in Tapes.Where(t => !ids.Contains(t.A) || !ids.Contains(t.B)).ToList()) RemoveTape(dead);
        var onBoard = Data.Sheets.Select(s => s.Id).ToHashSet();
        foreach (var tape in Tapes.Where(t => onBoard.Contains(t.A) && onBoard.Contains(t.B))) AddTapeView(tape);
        PositionTapes();
    }

    private TapeView AddTapeView(Tape tape)
    {
        var view = new TapeView(tape);
        Panel.SetZIndex(view, 1_000_000);
        AutomationProperties.SetName(view, L.T("胶带"));
        // 胶带只是看的：点击直接穿透到下面的清单，不会挡住勾选框。撕胶带在清单的右键菜单里
        view.IsHitTestVisible = false;
        BoardCanvas.Children.Add(view);
        _tapeViews[tape.Id] = view;
        return view;
    }

    /// <summary>胶带总是贴在两张清单的接缝正中。清单移动或变高时重新算位置。</summary>
    private void PositionTapes()
    {
        foreach (var tape in Tapes)
        {
            if (!_tapeViews.TryGetValue(tape.Id, out var view)) continue;
            var a = SheetViewOf(tape.A);
            var b = SheetViewOf(tape.B);
            if (a is null || b is null) continue;
            var (horizontal, center) = Seam(RectOf(a), RectOf(b));
            view.Horizontal = horizontal;
            view.Width = horizontal ? TapeView.Long : TapeView.Short;
            view.Height = horizontal ? TapeView.Short : TapeView.Long;
            Canvas.SetLeft(view, Ui.Snap(center.X - view.Width / 2));
            Canvas.SetTop(view, Ui.Snap(center.Y - view.Height / 2));
        }
    }

    /// <summary>两张清单之间的接缝：左右相邻时横着贴，上下相邻时竖着贴。</summary>
    private static (bool Horizontal, Point Center) Seam(Rect a, Rect b)
    {
        double gapX = Math.Max(b.Left - a.Right, a.Left - b.Right);
        double gapY = Math.Max(b.Top - a.Bottom, a.Top - b.Bottom);
        if (gapX >= gapY)
        {
            double x = b.Left >= a.Right ? (a.Right + b.Left) / 2 : (b.Right + a.Left) / 2;
            double top = Math.Max(a.Top, b.Top), bottom = Math.Min(a.Bottom, b.Bottom);
            // 贴在顶部那排装订孔的高度，那里没有可点的东西
            double y = bottom > top ? top + 12 : (a.Top + a.Bottom + b.Top + b.Bottom) / 4;
            return (true, new Point(x, y));
        }
        else
        {
            double y = b.Top >= a.Bottom ? (a.Bottom + b.Top) / 2 : (b.Bottom + a.Top) / 2;
            double left = Math.Max(a.Left, b.Left), right = Math.Min(a.Right, b.Right);
            // 靠右贴，避开下面那张清单正中的图钉
            double x = right > left ? Math.Max(left + TapeView.Short, right - 52) : (a.Left + a.Right + b.Left + b.Right) / 4;
            return (false, new Point(x, y));
        }
    }

    // ---------- 贴胶带：点胶带座，再依次点两张清单 ----------

    private void StartTapeMode(Point mouse)
    {
        if (Data.Sheets.Count < 2)
        {
            Chomp();
            Toast(L.T("至少要有两张清单才能用胶带粘"));
            return;
        }

        _pulling = true;
        _picked.Clear();
        _strip = new TapeStrip { From = ExitPoint(), To = mouse };
        TapeLayer.Children.Add(_strip);
        Mouse.OverrideCursor = Cursors.Cross;
        Toast(L.T("点第一张清单（右键取消）"));
    }

    private Point ExitPoint() => Dispenser.TranslatePoint(TapeExit, TapeLayer);

    private void TapeMouseMove(object sender, MouseEventArgs e)
    {
        if (!_pulling || _strip is null) return;
        _strip.To = e.GetPosition(TapeLayer);
        // 胶带被拉动时，胶带卷跟着转
        if (++_spinFrame % 6 == 0) Dispenser.Source = Pixel.Dispenser(_spinFrame / 6);
    }

    private void TapeMouseClick(object sender, MouseButtonEventArgs e)
    {
        if (!_pulling) return;

        // 再点一下胶带座：收回胶带
        if (Dispenser.IsMouseOver)
        {
            e.Handled = true;
            CancelPull(L.T("胶带缩回去了"));
            return;
        }

        // 点到板子以外（比如工具栏）：收回胶带，那次点击照常生效
        var onHost = e.GetPosition(BoardHost);
        if (onHost.X < 0 || onHost.Y < 0 || onHost.X > BoardHost.ActualWidth || onHost.Y > BoardHost.ActualHeight)
        {
            CancelPull(null);
            return;
        }

        // 板子里的点击都由胶带处理，不会误触勾选框或拖动
        e.Handled = true;
        var onBoard = e.GetPosition(BoardCanvas);
        var hit = BoardCanvas.Children.OfType<SheetView>()
            .Where(v => RectOf(v).Contains(onBoard))
            .OrderByDescending(Panel.GetZIndex)
            .FirstOrDefault();
        if (hit is null) return;

        if (_picked.Remove(hit))
        {
            // 再点一次同一张：取消选它
            hit.SetHighlight(false);
            Toast(L.T("点第一张清单（右键取消）"));
            return;
        }

        _picked.Add(hit);
        hit.SetHighlight(true);
        if (_picked.Count < 2)
        {
            Toast(L.T("再点第二张清单"));
            return;
        }

        var (first, second) = (_picked[0], _picked[1]);
        EndTapeMode();
        Cut(first, second);
    }

    /// <summary>退出贴胶带状态（不处理胶带本身的去留）。</summary>
    private void EndTapeMode()
    {
        _pulling = false;
        Mouse.OverrideCursor = null;
        Dispenser.Source = Pixel.Dispenser(0);
    }

    private void CancelPull(string? message)
    {
        if (!_pulling) return;
        EndTapeMode();
        Retract(message);
    }

    private void ClearPicked()
    {
        foreach (var view in _picked) view.SetHighlight(false);
        _picked.Clear();
    }

    /// <summary>没粘上：胶带分几步缩回胶带座。</summary>
    private void Retract(string? message)
    {
        ClearPicked();
        var strip = _strip;
        _strip = null;
        if (message is not null) Toast(message);
        if (strip is null) return;

        var start = strip.To;
        var end = strip.From;
        double[] steps = { 0.35, 0.65, 0.88, 1 };
        int i = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TapeFrameMs) };
        timer.Tick += (_, _) =>
        {
            if (i >= steps.Length)
            {
                timer.Stop();
                TapeLayer.Children.Remove(strip);
                return;
            }
            strip.To = start + (end - start) * steps[i++];
        };
        timer.Start();
    }

    /// <summary>切割器“咔”地一抖。</summary>
    private void Chomp()
    {
        var move = (TranslateTransform)Dispenser.RenderTransform;
        var x = new DoubleAnimationUsingKeyFrames();
        var y = new DoubleAnimationUsingKeyFrames();
        (double X, double Y)[] frames = { (0, 2), (2, 0), (-2, 1), (1, 0), (0, 0) };
        for (int i = 0; i < frames.Length; i++)
        {
            var at = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * TapeFrameMs));
            x.KeyFrames.Add(new DiscreteDoubleKeyFrame(frames[i].X, at));
            y.KeyFrames.Add(new DiscreteDoubleKeyFrame(frames[i].Y, at));
        }
        move.BeginAnimation(TranslateTransform.XProperty, x);
        move.BeginAnimation(TranslateTransform.YProperty, y);
    }

    private void Cut(SheetView first, SheetView second)
    {
        ClearPicked();
        if (_strip is not null) TapeLayer.Children.Remove(_strip);
        _strip = null;
        Chomp();

        if (GroupOf(first.Sheet.Id).Contains(second.Sheet.Id))
        {
            Toast(L.T("这两张已经粘在一起了"));
            return;
        }
        Join(first, second);
    }

    /// <summary>第二张（连同和它粘着的）分几步挪到第一张旁边，然后在接缝上贴一段胶带。</summary>
    private void Join(SheetView a, SheetView b)
    {
        var (anchor, dx, dy) = PickSpot(a, b);
        var movers = GroupViews(b.Sheet.Id).Select(v => (View: v, X: Canvas.GetLeft(v), Y: Canvas.GetTop(v))).ToList();
        foreach (var (view, _, _) in movers) BringToFront(view);

        double[] steps = { 0.3, 0.62, 0.86, 1 };
        int i = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TapeFrameMs) };
        timer.Tick += (_, _) =>
        {
            if (i < steps.Length)
            {
                double f = steps[i++];
                foreach (var (view, ox, oy) in movers)
                {
                    Canvas.SetLeft(view, Ui.Snap(ox + dx * f));
                    Canvas.SetTop(view, Ui.Snap(oy + dy * f));
                }
                PositionTapes();
                PositionLinks();
                return;
            }

            timer.Stop();
            foreach (var (view, _, _) in movers)
            {
                (view.Sheet.X, view.Sheet.Y) = BoardPlacement.SafeCoords(Canvas.GetLeft(view), Canvas.GetTop(view));
            }
            var tape = new Tape { A = anchor.Sheet.Id, B = b.Sheet.Id };
            AddTape(tape);
            var tapeView = AddTapeView(tape);
            PositionTapes();
            PositionLinks();
            AnimateStick(tapeView);
            SaveMoved();
            Toast(L.T("粘好了，拖动其中任意一张就会一起走"));
        };
        timer.Start();
    }

    /// <summary>
    /// 找第二张（连同和它粘着的）该挪去的位置：尽量少挪。
    /// 先在第一张的上下左右四边找，左右贴时保留原来的高度，上下贴时保留原来的左右位置，
    /// 只保证接缝处重叠得够贴胶带；会压到组里其他清单的位置不要。
    /// 第一张四边都被占了，就改贴到它所在组里别的清单旁边。返回实际贴着的那张和要挪的距离。
    /// </summary>
    private (SheetView Anchor, double Dx, double Dy) PickSpot(SheetView a, SheetView b)
    {
        const double minOverlap = 64;
        var rb = RectOf(b);
        var moving = GroupViews(b.Sheet.Id);
        var staying = GroupViews(a.Sheet.Id).Where(v => !moving.Contains(v)).ToList();
        var movingRects = moving.Select(RectOf).ToList();
        var stayingRects = staying.Select(RectOf).ToList();

        // 第一张优先，其次是组里离第二张近的
        var anchors = new List<SheetView> { a };
        anchors.AddRange(staying.Where(v => v != a).OrderBy(v => Distance(RectOf(v), rb)));

        (SheetView Anchor, double Dx, double Dy)? best = null;
        double bestCost = double.MaxValue;
        foreach (var anchor in anchors)
        {
            var ra = RectOf(anchor);
            double keepY = Math.Clamp(rb.Top, ra.Top - rb.Height + minOverlap, ra.Bottom - minOverlap);
            double keepX = Math.Clamp(rb.Left, ra.Left - rb.Width + minOverlap, ra.Right - minOverlap);
            var spots = new[]
            {
                new Point(ra.Right + TapeGap, keepY),
                new Point(ra.Left - rb.Width - TapeGap, keepY),
                new Point(keepX, ra.Bottom + TapeGap),
                new Point(keepX, ra.Top - rb.Height - TapeGap),
            };
            foreach (var spot in spots)
            {
                double dx = Ui.Snap(spot.X - rb.Left), dy = Ui.Snap(spot.Y - rb.Top);
                var moved = movingRects.Select(r => new Rect(r.X + dx, r.Y + dy, r.Width, r.Height)).ToList();
                // 留 1 个单位的余量，紧贴着的不算压住
                if (moved.Any(m => stayingRects.Any(s => Shrink(s).IntersectsWith(Shrink(m))))) continue;

                // 换了贴着的清单要多付一点代价：能贴第一张就贴第一张
                double cost = Math.Sqrt(dx * dx + dy * dy) + (anchor == a ? 0 : 160);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = (anchor, dx, dy);
                }
            }
        }
        if (best is { } found) return found;

        // 哪儿都放不下（极少见）：放到整组的右边
        double right = stayingRects.Count > 0 ? stayingRects.Max(r => r.Right) : RectOf(a).Right;
        return (a, Ui.Snap(right + TapeGap - rb.Left), Ui.Snap(RectOf(a).Top - rb.Top));
    }

    private static Rect Shrink(Rect r) => new(r.X + Pixel.U, r.Y + Pixel.U, Math.Max(0, r.Width - 2 * Pixel.U), Math.Max(0, r.Height - 2 * Pixel.U));

    private static double Distance(Rect a, Rect b)
    {
        double dx = (a.Left + a.Width / 2) - (b.Left + b.Width / 2), dy = (a.Top + a.Height / 2) - (b.Top + b.Height / 2);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>新贴的胶带从一端展开，再轻轻按下去。</summary>
    private static void AnimateStick(TapeView view)
    {
        var scale = new ScaleTransform();
        var press = new TranslateTransform();
        view.RenderTransformOrigin = view.Horizontal ? new Point(0, 0.5) : new Point(0.5, 0);
        view.RenderTransform = new TransformGroup { Children = { scale, press } };

        var grow = new DoubleAnimationUsingKeyFrames();
        var drop = new DoubleAnimationUsingKeyFrames();
        (double S, double Y)[] frames = { (0.25, -4), (0.55, -3), (0.85, -2), (1, -1), (1, 0) };
        for (int i = 0; i < frames.Length; i++)
        {
            var at = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * TapeFrameMs));
            grow.KeyFrames.Add(new DiscreteDoubleKeyFrame(frames[i].S, at));
            drop.KeyFrames.Add(new DiscreteDoubleKeyFrame(frames[i].Y, at));
        }
        scale.BeginAnimation(view.Horizontal ? ScaleTransform.ScaleXProperty : ScaleTransform.ScaleYProperty, grow);
        press.BeginAnimation(TranslateTransform.YProperty, drop);
    }

    // ---------- 撕胶带 ----------

    /// <summary>胶带被揭起来消失；如果两张清单因此不再相连，第二组往外让开一点。</summary>
    private void TearTape(Tape tape)
    {
        if (!_tapeViews.TryGetValue(tape.Id, out var view)) return;
        bool horizontal = view.Horizontal;
        var a = SheetViewOf(tape.A);
        var b = SheetViewOf(tape.B);

        var scale = new ScaleTransform();
        var lift = new TranslateTransform();
        view.RenderTransformOrigin = horizontal ? new Point(1, 0.5) : new Point(0.5, 1);
        view.RenderTransform = new TransformGroup { Children = { scale, lift } };
        (double S, double Y, double O)[] frames = { (1, -2, 1), (0.7, -5, 0.8), (0.4, -9, 0.55), (0.15, -14, 0.25), (0, -18, 0) };
        int i = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TapeFrameMs) };
        timer.Tick += (_, _) =>
        {
            if (i < frames.Length)
            {
                var (s, y, o) = frames[i++];
                if (horizontal) scale.ScaleX = s; else scale.ScaleY = s;
                lift.Y = y;
                view.Opacity = o;
                return;
            }

            timer.Stop();
            BoardCanvas.Children.Remove(view);
            _tapeViews.Remove(tape.Id);
            RemoveTape(tape);
            if (a is not null && b is not null && !GroupOf(a.Sheet.Id).Contains(b.Sheet.Id)) NudgeApart(a, b, horizontal);
            Save();
            Toast(L.T("胶带撕下来了"));
        };
        timer.Start();
    }

    private void NudgeApart(SheetView a, SheetView b, bool horizontal)
    {
        var ra = RectOf(a);
        var rb = RectOf(b);
        double sign = horizontal ? Math.Sign(rb.Left - ra.Left) : Math.Sign(rb.Top - ra.Top);
        if (sign == 0) sign = 1;
        var movers = GroupViews(b.Sheet.Id).Select(v => (View: v, X: Canvas.GetLeft(v), Y: Canvas.GetTop(v))).ToList();
        double[] steps = { 6, 10, 12 };
        int i = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TapeFrameMs) };
        timer.Tick += (_, _) =>
        {
            double d = sign * steps[i++];
            foreach (var (view, ox, oy) in movers)
            {
                Canvas.SetLeft(view, horizontal ? ox + d : ox);
                Canvas.SetTop(view, horizontal ? oy : oy + d);
                (view.Sheet.X, view.Sheet.Y) = BoardPlacement.SafeCoords(Canvas.GetLeft(view), Canvas.GetTop(view));
            }
            PositionTapes();
            PositionLinks();
            if (i < steps.Length) return;
            timer.Stop();
            SaveMoved();
        };
        timer.Start();
    }

    // ---------- 摆整齐时把粘着的当作一块 ----------

    /// <summary>清单按胶带分组；没粘的各自一组。</summary>
    private List<List<SheetView>> SheetGroups(List<SheetView> sheets)
    {
        var seen = new HashSet<string>();
        var groups = new List<List<SheetView>>();
        foreach (var view in sheets)
        {
            if (seen.Contains(view.Sheet.Id)) continue;
            var ids = GroupOf(view.Sheet.Id);
            seen.UnionWith(ids);
            groups.Add(sheets.Where(v => ids.Contains(v.Sheet.Id)).ToList());
        }
        return groups;
    }
}
