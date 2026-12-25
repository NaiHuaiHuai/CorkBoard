using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CorkBoard;

/// <summary>
/// 新手教程：整个窗口压暗，用一圈闪动的黄色像素框“聚光”到要讲的按钮上，
/// 旁边一张钉着图钉的黄色便签写一两句说明，带小三角指着那个按钮。
/// 动效都是一格一格跳的：打开时窗口分几下暗下来、便签从上面落下；换一步时聚光灯滑到新按钮、便签落到新位置。
/// 最后一步有“不再显示”勾选框：不勾的话，下次打开软件还会出现。
/// </summary>
public partial class MainWindow
{
    private sealed record TutorialStep(Func<FrameworkElement?> Target, string Title, Func<string> Body);

    private List<TutorialStep> _tutorialSteps = new();
    private int _tutorialIndex;
    private bool _tutorialOpen;
    private bool _tutorialDontShow;
    private Rect _spot = Rect.Empty;           // 当前聚光灯的位置（窗口坐标），Empty 表示没有聚光（欢迎、结束页）
    private readonly Path _tutorialDim = new() { Fill = new SolidColorBrush(Color.FromArgb(0xB4, 0x14, 0x0C, 0x06)), IsHitTestVisible = false };
    private readonly Border _tutorialRing = new()
    {
        BorderBrush = Pixel.Brush(0xF7D154),
        BorderThickness = new Thickness(4),
        IsHitTestVisible = false,
        Child = new Border { BorderBrush = Pixel.Brush(0x2B1B10), BorderThickness = new Thickness(2) },
    };
    private Grid? _tutorialCard;
    private Polygon? _tutorialArrow;
    private DispatcherTimer? _spotTimer;
    private readonly DispatcherTimer _ringBlink = new() { Interval = TimeSpan.FromMilliseconds(420) };

    private static string KeyOf(string id) => Hotkeys.Inline(Shortcuts.Label(id));

    private void InitTutorial()
    {
        _tutorialSteps = new List<TutorialStep>
        {
            new(() => null, L.T("欢迎来到软木板"), () =>
                L.T("随手记下灵感和 bug，再交给 AI 整理成能勾选的清单。花半分钟认识一下这块板子吧。")),
            new(() => NewNoteButton, L.T("随手记一张"), () =>
                L.T($"点这里，或者在任何软件里按 {KeyOf(Shortcuts.QuickNote)}，写完按 {KeyOf(Shortcuts.QuickSave)} 就贴到板上了。")),
            new(() => NewClipButton, L.T("用夹子归类"), () =>
                L.T("把同一主题的便签拖到夹子上夹住，点夹子可以一页一页翻看。")),
            new(() => OrganizeButton, L.T("交给 AI 整理"), () =>
                L.T("把便签整理成能勾选的清单。先给你预览，确认后才贴到板上，随时能撤销。")),
            new(() => BoardButton, L.T("多块木板"), () =>
                L.T($"点木板名可以新建、切换木板，把不同的事分开放。按 {KeyOf(Shortcuts.NextBoard)} 快速切换。")),
            new(() => BoardHost, L.T("贴图片和截图"), () =>
                L.T($"按 {KeyOf(Shortcuts.PasteImage)} 粘贴截图，或者把图片拖进来；在任何软件里按 {KeyOf(Shortcuts.Capture)} 框选屏幕直接钉上。右键任何东西都能删除，6 秒内可以撤销。")),
            new(() => _drawerHandle, L.T("抽屉"), () =>
                L.T($"做完的清单拖到这里收起来，板面更清爽。点拉手或按 {KeyOf(Shortcuts.Drawer)} 拉开看。")),
            new(() => Dispenser, L.T("胶带"), () =>
                L.T("点一下胶带座，再依次点两张清单，就把它们粘成一组，拖一张会一起走。")),
            new(() => ZoomBar, L.T("大底板和图钉红线"), () =>
                L.T("右键拖动大底板，滚轮缩放视角；按住任意图钉拖到另一枚图钉上缠红线，串成思维导图和思维链，交给 AI 整理会更准。")),
            new(() => SettingsButton, L.T("搜索和设置"), () =>
                L.T($"按 {KeyOf(Shortcuts.Search)} 搜所有木板。AI、快捷键、备份都在设置里，所有快捷键都能改。")),
            new(() => null, L.T("准备好了"), () =>
                L.T("开始记第一张便签吧。这个教程以后也能在「设置」里再看一遍。")),
        };

        _ringBlink.Tick += (_, _) =>
        {
            // 聚光灯的框在亮黄和浅黄之间跳，像在招手
            var brush = (SolidColorBrush)_tutorialRing.BorderBrush;
            _tutorialRing.BorderBrush = brush.Color == Color.FromRgb(0xF7, 0xD1, 0x54) ? Pixel.Brush(0xFFF1A8) : Pixel.Brush(0xF7D154);
        };
        TutorialLayer.Children.Add(_tutorialDim);
        TutorialLayer.Children.Add(_tutorialRing);
        TutorialLayer.SizeChanged += (_, _) => { if (_tutorialOpen) ShowStep(_tutorialIndex, animate: false); };
        // 点暗处不做事，只挡住下面的板子
        TutorialLayer.MouseLeftButtonDown += (_, e) => e.Handled = true;
        TutorialLayer.MouseRightButtonUp += (_, e) => e.Handled = true;

        Loaded += (_, _) =>
        {
            if (Settings.TutorialOff != true)
                Dispatcher.BeginInvoke(() => ShowTutorial(), DispatcherPriority.ContextIdle);
        };
    }

    // ---------- 打开、关闭 ----------

    public void ShowTutorial()
    {
        if (_tutorialOpen) return;
        CloseOverlay();
        CancelPull(null);
        _tutorialOpen = true;
        _tutorialDontShow = Settings.TutorialOff == true;
        _tutorialIndex = 0;
        _spot = Rect.Empty;
        TutorialLayer.Visibility = Visibility.Visible;
        Keyboard.Focus(this);
        _ringBlink.Start();

        // 窗口分几下暗下来
        _tutorialDim.BeginAnimation(OpacityProperty, Steps(new double[] { 0, 0.35, 0.7, 1 }, 45));
        ShowStep(0, animate: true);
    }

    private void CloseTutorial(bool finished)
    {
        if (!_tutorialOpen) return;
        _tutorialOpen = false;
        _ringBlink.Stop();
        _spotTimer?.Stop();
        // 只有走到最后一步并勾了“不再显示”才记住；跳过、Esc 都当没勾
        bool off = finished && _tutorialDontShow;
        Settings.TutorialOff = off ? true : null;
        Save();

        var fade = Steps(new double[] { 1, 0.6, 0.25, 0 }, 40);
        fade.Completed += (_, _) =>
        {
            if (_tutorialOpen) return;
            TutorialLayer.Visibility = Visibility.Collapsed;
            if (_tutorialCard is not null) TutorialLayer.Children.Remove(_tutorialCard);
            if (_tutorialArrow is not null) TutorialLayer.Children.Remove(_tutorialArrow);
            _tutorialCard = null;
            _tutorialArrow = null;
            _tutorialDim.BeginAnimation(OpacityProperty, null);
            _tutorialDim.Opacity = 1;
            ShowCredits();
        };
        _tutorialDim.BeginAnimation(OpacityProperty, fade);
        if (_tutorialCard is not null) _tutorialCard.BeginAnimation(OpacityProperty, Steps(new double[] { 1, 0.5, 0 }, 40));
        if (_tutorialArrow is not null) _tutorialArrow.Visibility = Visibility.Collapsed;
        _tutorialRing.Visibility = Visibility.Collapsed;
        Keyboard.Focus(this);
        if (finished) Toast(off ? L.T("教程不会再自动出现了，设置里可以再看") : L.T("下次打开还会显示教程，可以在最后勾「不再显示」"));
    }

    /// <summary>教程打开时，所有按键都在这里处理（不触发软件的其他快捷键）。</summary>
    private void TutorialKey(KeyEventArgs e)
    {
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape: CloseTutorial(finished: false); break;
            case Key.Right: case Key.Enter: case Key.Space: case Key.PageDown: Next(); break;
            case Key.Left: case Key.PageUp: Prev(); break;
        }
    }

    private void Next()
    {
        if (_tutorialIndex >= _tutorialSteps.Count - 1) CloseTutorial(finished: true);
        else ShowStep(_tutorialIndex + 1, animate: true);
    }

    private void Prev()
    {
        if (_tutorialIndex > 0) ShowStep(_tutorialIndex - 1, animate: true);
    }

    // ---------- 每一步 ----------

    private void ShowStep(int index, bool animate)
    {
        _tutorialIndex = index;
        var step = _tutorialSteps[index];
        var target = step.Target();
        Rect to = Rect.Empty;
        if (target is not null && target.IsVisible && target.ActualWidth > 0)
        {
            var box = target.TransformToVisual(TutorialLayer).TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
            box.Inflate(8, 8);
            // 板面这种大区域只圈出来，不用放太大
            to = Rect.Intersect(box, new Rect(4, 4, TutorialLayer.ActualWidth - 8, TutorialLayer.ActualHeight - 8));
        }

        BuildCard(index, step);
        if (animate) MoveSpot(to);
        else SetSpot(to);
    }

    /// <summary>聚光灯一格一格滑到新位置（6 帧，先快后慢）。从没有聚光到有聚光时，从窗口正中长出来。</summary>
    private void MoveSpot(Rect to)
    {
        _spotTimer?.Stop();
        var from = _spot;
        if (from.IsEmpty && to.IsEmpty) { SetSpot(to); return; }
        var center = new Rect(TutorialLayer.ActualWidth / 2, TutorialLayer.ActualHeight / 2, 0, 0);
        if (from.IsEmpty) from = to.IsEmpty ? center : new Rect(to.X + to.Width / 2, to.Y + to.Height / 2, 0, 0);
        var end = to.IsEmpty ? new Rect(from.X + from.Width / 2, from.Y + from.Height / 2, 0, 0) : to;

        int frame = 0;
        const int frames = 6;
        _spotTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(32) };
        _spotTimer.Tick += (_, _) =>
        {
            frame++;
            double t = (double)frame / frames;
            double e = 1 - (1 - t) * (1 - t);
            var r = new Rect(
                Lerp(from.X, end.X, e), Lerp(from.Y, end.Y, e),
                Math.Max(0, Lerp(from.Width, end.Width, e)), Math.Max(0, Lerp(from.Height, end.Height, e)));
            if (frame >= frames)
            {
                _spotTimer!.Stop();
                SetSpot(to);
                PlaceCard(to);
                return;
            }
            SetSpot(r);
        };
        // 便签先收起来，聚光灯到位后再落到新位置
        if (_tutorialCard is not null) _tutorialCard.Opacity = 0;
        if (_tutorialArrow is not null) _tutorialArrow.Visibility = Visibility.Collapsed;
        _spotTimer.Start();
    }

    private static double Lerp(double a, double b, double t) => Math.Round(a + (b - a) * t);

    /// <summary>暗层挖出聚光灯的洞，黄框套在洞上。</summary>
    private void SetSpot(Rect spot)
    {
        _spot = spot;
        var all = new RectangleGeometry(new Rect(0, 0, TutorialLayer.ActualWidth, TutorialLayer.ActualHeight));
        bool has = !spot.IsEmpty && spot.Width > 0 && spot.Height > 0;
        _tutorialDim.Data = has ? new CombinedGeometry(GeometryCombineMode.Exclude, all, new RectangleGeometry(spot)) : all;
        _tutorialRing.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (has)
        {
            Canvas.SetLeft(_tutorialRing, Math.Round(spot.X - 2));
            Canvas.SetTop(_tutorialRing, Math.Round(spot.Y - 2));
            _tutorialRing.Width = Math.Round(spot.Width + 4);
            _tutorialRing.Height = Math.Round(spot.Height + 4);
        }
        if (_spotTimer is null || !_spotTimer.IsEnabled) PlaceCard(spot);
    }

    /// <summary>讲解便签：标题、说明、进度方块、按钮。最后一步换成“不再显示”勾选框和“开始使用”。</summary>
    private void BuildCard(int index, TutorialStep step)
    {
        if (_tutorialCard is not null) TutorialLayer.Children.Remove(_tutorialCard);
        if (_tutorialArrow is not null) TutorialLayer.Children.Remove(_tutorialArrow);
        bool last = index == _tutorialSteps.Count - 1;
        bool first = index == 0;

        var card = new Grid { Width = first || last ? 420 : 340, Opacity = 0, RenderTransform = new TranslateTransform() };
        card.Children.Add(new PixelFrame { Fill = Pixel.NoteColors[0], ShadowDepth = 3, DogEar = 8, Band = 8, Speckle = true });
        var pin = Ui.Sprite(Pixel.Pin("bug"));
        pin.HorizontalAlignment = HorizontalAlignment.Center;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(0, 2, 6, 0);
        card.Children.Add(pin);

        var body = new StackPanel { Margin = new Thickness(20, 28, 26, 20) };
        var title = Ui.Text(step.Title, size: 24, wrap: false);
        AutomationProperties.SetAutomationId(title, "TutorialTitle");
        body.Children.Add(title);
        var text = Ui.Text(step.Body());
        text.Margin = new Thickness(0, 8, 0, 14);
        AutomationProperties.SetAutomationId(text, "TutorialText");
        body.Children.Add(text);

        if (last)
        {
            // “不再显示”：像素勾选框
            var check = new Button { Style = Ui.Style("BareBtn"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var box = Ui.Sprite(_tutorialDontShow ? Pixel.CheckDone : Pixel.CheckEmpty);
            box.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(box);
            var label = Ui.Text(L.T("不再显示"), Pixel.Ink, wrap: false);
            label.Margin = new Thickness(8, 0, 0, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            check.Content = row;
            AutomationProperties.SetAutomationId(check, "TutorialDontShow");
            AutomationProperties.SetName(check, L.T("不再显示"));
            AutomationProperties.SetItemStatus(check, _tutorialDontShow ? "checked" : "unchecked");
            check.Click += (_, _) =>
            {
                _tutorialDontShow = !_tutorialDontShow;
                box.Source = _tutorialDontShow ? Pixel.CheckDone : Pixel.CheckEmpty;
                AutomationProperties.SetItemStatus(check, _tutorialDontShow ? "checked" : "unchecked");
            };
            body.Children.Add(check);
        }

        // 底部：进度方块 + 按钮
        var footer = new DockPanel { LastChildFill = false };
        var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < _tutorialSteps.Count; i++)
        {
            dots.Children.Add(new Border
            {
                Width = i == index ? 14 : 8,
                Height = 8,
                Margin = new Thickness(0, 0, 4, 0),
                Background = i == index ? Pixel.Brush(0xE8A84A) : i < index ? Pixel.Brush(0xB89A5A) : Pixel.Brush(0xE9D9A8),
                BorderBrush = Pixel.Ink,
                BorderThickness = new Thickness(i == index ? 2 : 1),
            });
        }
        AutomationProperties.SetAutomationId(dots, "TutorialProgress");
        AutomationProperties.SetName(dots, $"{index + 1}/{_tutorialSteps.Count}");
        DockPanel.SetDock(dots, Dock.Left);
        footer.Children.Add(dots);

        var next = Ui.Btn(last ? L.T("开始使用") : first ? L.T("开始") : L.T("下一步"), Next, Pixel.Brush(0xE8A84A), "TutorialNext");
        next.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(next, Dock.Right);
        footer.Children.Add(next);
        if (index > 0)
        {
            var prev = Ui.Btn(L.T("上一步"), Prev, id: "TutorialPrev");
            prev.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(prev, Dock.Right);
            footer.Children.Add(prev);
        }
        body.Children.Add(footer);
        card.Children.Add(body);
        if (!last)
        {
            // 跳过：放在便签右上角，不和底部按钮抢地方
            var skip = Ui.Bare(L.T("跳过 ›"), L.T("跳过教程"), () => ShowStep(_tutorialSteps.Count - 1, animate: true));
            AutomationProperties.SetAutomationId(skip, "TutorialSkip");
            skip.HorizontalAlignment = HorizontalAlignment.Right;
            skip.VerticalAlignment = VerticalAlignment.Top;
            skip.Margin = new Thickness(0, 14, 20, 0);
            card.Children.Add(skip);
        }

        _tutorialCard = card;
        TutorialLayer.Children.Add(card);
        _tutorialArrow = new Polygon
        {
            Fill = Pixel.NoteColors[0],
            Stroke = Pixel.Ink,
            StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Miter,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        TutorialLayer.Children.Add(_tutorialArrow);
    }

    /// <summary>
    /// 便签放在聚光灯的下面、上面、右边或左边（哪边放得下放哪边），小三角指着按钮；
    /// 没有聚光灯时放在窗口正中。放好后从上面一格一格落下来。
    /// </summary>
    private void PlaceCard(Rect spot)
    {
        if (_tutorialCard is not { } card || _tutorialArrow is not { } arrow) return;
        card.Measure(new Size(card.Width, double.PositiveInfinity));
        double cw = card.Width, ch = card.DesiredSize.Height;
        double W = TutorialLayer.ActualWidth, H = TutorialLayer.ActualHeight;
        const double gap = 18, margin = 12;
        double x, y;
        string side;

        if (spot.IsEmpty)
        {
            x = (W - cw) / 2;
            y = (H - ch) / 2;
            side = "";
        }
        else if (spot.Bottom + gap + ch < H - margin)
        {
            side = "below";
            x = spot.X + spot.Width / 2 - cw / 2;
            y = spot.Bottom + gap;
        }
        else if (spot.Y - gap - ch > margin)
        {
            side = "above";
            x = spot.X + spot.Width / 2 - cw / 2;
            y = spot.Y - gap - ch;
        }
        else if (spot.Right + gap + cw < W - margin)
        {
            side = "right";
            x = spot.Right + gap;
            y = spot.Y + spot.Height / 2 - ch / 2;
        }
        else if (spot.X - gap - cw > margin)
        {
            side = "left";
            x = spot.X - gap - cw;
            y = spot.Y + spot.Height / 2 - ch / 2;
        }
        else
        {
            // 聚光灯太大（比如整块板面）：放在它里面靠下的正中
            side = "";
            x = spot.X + spot.Width / 2 - cw / 2;
            y = spot.Bottom - ch - 40;
        }
        x = Math.Round(Math.Clamp(x, margin, Math.Max(margin, W - cw - margin)));
        y = Math.Round(Math.Clamp(y, margin, Math.Max(margin, H - ch - margin)));
        Canvas.SetLeft(card, x);
        Canvas.SetTop(card, y);

        // 小三角：从便签边上指向按钮
        const double a = 12;
        arrow.Visibility = side.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        double tx = Math.Clamp(spot.X + spot.Width / 2, x + 24, x + cw - 24);
        double ty = Math.Clamp(spot.Y + spot.Height / 2, y + 24, y + ch - 24);
        arrow.Points = side switch
        {
            "below" => new PointCollection { new(tx - a, y + 2), new(tx, y - a), new(tx + a, y + 2) },
            "above" => new PointCollection { new(tx - a, y + ch - 2), new(tx, y + ch + a), new(tx + a, y + ch - 2) },
            "right" => new PointCollection { new(x + 2, ty - a), new(x - a, ty), new(x + 2, ty + a) },
            "left" => new PointCollection { new(x + cw - 2, ty - a), new(x + cw + a, ty), new(x + cw - 2, ty + a) },
            _ => new PointCollection(),
        };

        // 落下来：一格一格往下，最后轻轻弹一下
        var drop = (TranslateTransform)card.RenderTransform;
        drop.BeginAnimation(TranslateTransform.YProperty, Steps(new double[] { -24, -12, -4, 2, 0 }, 34));
        card.BeginAnimation(OpacityProperty, Steps(new double[] { 0, 0.6, 1 }, 34));
        arrow.BeginAnimation(OpacityProperty, Steps(new double[] { 0, 0, 1 }, 60));
    }

    // ---------- 制作者名片 ----------

    private const string CreditEmail = "naihuaihuai2468@gmail.com";
    private const string CreditGithub = "NaiHuaiHuai";
    private Grid? _credits;

    /// <summary>
    /// 教程结束后（看完、跳过、Esc 都算）从窗口下方升起一张像素名片：软木板 + 制作者邮箱 + GitHub。
    /// 停几秒后自己落下去；鼠标停在上面时不走，点一下或点 × 马上收起。
    /// </summary>
    private void ShowCredits()
    {
        if (_credits is not null) Root.Children.Remove(_credits);
        var card = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 96),
            Cursor = Cursors.Hand,
            RenderTransform = new TranslateTransform(),
        };
        Grid.SetRowSpan(card, 2);
        Panel.SetZIndex(card, 50);
        card.Children.Add(new PixelFrame { Fill = Pixel.Paper, ShadowDepth = 3, Holes = true, Speckle = true });
        var pin = Ui.Sprite(Pixel.Pin("todo"));
        pin.HorizontalAlignment = HorizontalAlignment.Center;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(0, 2, 6, 0);
        card.Children.Add(pin);

        var body = new StackPanel { Margin = new Thickness(26, 30, 34, 22) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var logo = Ui.Sprite(Pixel.AppIcon);
        logo.Margin = new Thickness(0, 0, 10, 0);
        logo.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(logo);
        var name = Ui.Text(L.T("软木板"), size: 24, wrap: false);
        name.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(name);
        body.Children.Add(head);
        body.Children.Add(new Border { Height = 2, Background = Pixel.Brush(0xE8A84A), Margin = new Thickness(0, 0, 0, 10) });

        FrameworkElement Line(string label, string value, string id)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(Ui.Text(label, Pixel.Muted, wrap: false));
            var text = Ui.Text(value, Pixel.Ink, wrap: false);
            AutomationProperties.SetAutomationId(text, id);
            row.Children.Add(text);
            return row;
        }
        body.Children.Add(Line(L.T("制作者邮箱："), CreditEmail, "CreditEmail"));
        body.Children.Add(Line(L.T("GitHub："), CreditGithub, "CreditGithub"));
        card.Children.Add(body);

        var close = Ui.Bare("×", L.T("关闭"), () => HideCredits());
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Margin = new Thickness(0, 12, 16, 0);
        AutomationProperties.SetAutomationId(close, "CreditClose");
        card.Children.Add(close);
        AutomationProperties.SetAutomationId(card, "Credits");

        _credits = card;
        Root.Children.Add(card);

        // 一格一格升上来，最后轻轻弹一下
        var rise = (TranslateTransform)card.RenderTransform;
        rise.BeginAnimation(TranslateTransform.YProperty, Steps(new double[] { 60, 34, 14, 2, -4, 0 }, 40));
        card.BeginAnimation(OpacityProperty, Steps(new double[] { 0, 0.5, 1 }, 40));

        // 停 6 秒自己走；鼠标停在上面时不走
        var stay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        stay.Tick += (_, _) =>
        {
            if (card.IsMouseOver) return;
            stay.Stop();
            HideCredits();
        };
        stay.Start();
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; stay.Stop(); HideCredits(); };
    }

    private void HideCredits()
    {
        if (_credits is not { } card) return;
        _credits = null;
        var drop = (TranslateTransform)card.RenderTransform;
        var anim = Steps(new double[] { 0, -6, 10, 34, 70 }, 40);
        anim.Completed += (_, _) => Root.Children.Remove(card);
        drop.BeginAnimation(TranslateTransform.YProperty, anim);
        card.BeginAnimation(OpacityProperty, Steps(new double[] { 1, 1, 0.7, 0.3, 0 }, 40));
    }

    private static DoubleAnimationUsingKeyFrames Steps(double[] values, int ms)
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        for (int i = 0; i < values.Length; i++)
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(values[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * ms))));
        return anim;
    }
}
