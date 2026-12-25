using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace CorkBoard;

/// <summary>多块木板：挂牌菜单、新建、改名、删除、切换动画。</summary>
public partial class MainWindow
{
    private const int SwitchFrameMs = 35;
    private static readonly double[] SlideSteps = { 0, 0.08, 0.22, 0.42, 0.64, 0.84, 1.0 };
    private Popup? _rack;

    private static BitmapSource BoardPin(int color) => Pixel.Pin((color % 4) switch
    {
        0 => "bug",
        1 => "todo",
        2 => "idea",
        _ => "green",
    });

    // ---------- 挂牌菜单 ----------

    private void ShowBoardRack()
    {
        if (_rack is { IsOpen: true }) { _rack.IsOpen = false; return; }

        var list = new StackPanel();
        var title = Ui.Text(L.T("我的木板"), Pixel.Muted, wrap: false);
        title.Margin = new Thickness(2, 0, 0, 8);
        list.Children.Add(title);

        var boards = _store.Index.Boards;
        for (int i = 0; i < boards.Count; i++)
        {
            var info = boards[i];
            bool current = info.Id == _store.Index.CurrentId;
            var (notes, sheets, clips) = _store.Counts(info);

            var line = new Grid { Width = 320 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var pin = Ui.Sprite(BoardPin(info.Color));
            pin.Margin = new Thickness(0, 0, 10, 0);
            pin.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(pin);
            var name = Ui.Text(info.Name, wrap: false);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1);
            line.Children.Add(name);
            var count = Ui.Text(notes + sheets + clips == 0 ? L.T("空") : L.T($"{notes} 便签 · {sheets} 清单"), Pixel.Muted, wrap: false);
            count.Margin = new Thickness(10, 0, 0, 0);
            count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(count, 2);
            line.Children.Add(count);

            string id = info.Id;
            var row = Ui.Btn("", () => { CloseRack(); SwitchTo(id); }, current ? Accent : null, $"BoardRow{i}");
            row.Content = line;
            row.Margin = new Thickness(0, 0, 0, 6);
            row.Padding = new Thickness(10, 6, 12, 8);
            AutomationProperties.SetName(row, info.Name);

            // 右键：改名、删除（原来那块板不能删）
            var menu = new ContextMenu { Style = Ui.Style("PixelMenu") };
            menu.Items.Add(MenuEntry(L.T("改名"), $"BoardRename{i}", () => { CloseRack(); RenameBoard(info); }));
            if (id != Store.MainId)
                menu.Items.Add(MenuEntry(L.T("删除"), $"BoardDelete{i}", () => { CloseRack(); DeleteBoard(info); }));
            row.ContextMenu = menu;
            list.Children.Add(row);
        }

        var add = Ui.Btn(L.T("+ 新木板"), () => { CloseRack(); NewBoard(); }, Pixel.Brush(0xC9D3DC), "BoardNew");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 6, 0, 0);
        list.Children.Add(add);
        var hint = Ui.Text(L.T("右键木板可以改名或删除，Ctrl+Tab 快速切换"), Pixel.Muted, wrap: false);
        hint.Margin = new Thickness(2, 10, 0, 0);
        if (L.IsEnglish)
        {
            // 英文提示比中文长，折成两行，菜单宽度跟木板列表一致
            hint.TextWrapping = TextWrapping.Wrap;
            hint.MaxWidth = 320;
        }
        list.Children.Add(hint);

        var panel = new Grid
        {
            // 弹出层不继承窗口的字体设置，要单独写
            Resources = Resources,
        };
        panel.SetResourceReference(TextElement.FontFamilyProperty, "PixelFont");
        TextElement.SetFontSize(panel, 16);
        TextOptions.SetTextFormattingMode(panel, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(panel, TextRenderingMode.Aliased);
        TextOptions.SetTextHintingMode(panel, TextHintingMode.Fixed);
        panel.UseLayoutRounding = true;
        panel.SnapsToDevicePixels = true;
        panel.Children.Add(new PixelFrame { Fill = Pixel.Paper, ShadowDepth = 3, Speckle = true, Holes = true });
        list.Margin = new Thickness(14, 18, 20, 18);
        panel.Children.Add(list);

        _rack = new Popup
        {
            Child = panel,
            PlacementTarget = BoardButton,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 6,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
        };
        _rack.IsOpen = true;
        AnimateRackDrop(panel);
    }

    /// <summary>挂牌菜单像被放下来一样，分几步落到位。</summary>
    private static void AnimateRackDrop(FrameworkElement panel)
    {
        var move = new TranslateTransform();
        panel.RenderTransform = move;
        var drop = new DoubleAnimationUsingKeyFrames();
        double[] ys = { -14, -6, 2, 0 };
        for (int i = 0; i < ys.Length; i++)
            drop.KeyFrames.Add(new DiscreteDoubleKeyFrame(ys[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * SwitchFrameMs))));
        move.BeginAnimation(TranslateTransform.YProperty, drop);
    }

    private void CloseRack()
    {
        if (_rack is not null) _rack.IsOpen = false;
    }

    private static MenuItem MenuEntry(string label, string id, Action onClick)
    {
        var item = new MenuItem { Style = Ui.Style("PixelMenuItem"), Header = label };
        AutomationProperties.SetAutomationId(item, id);
        item.Click += (_, _) => onClick();
        return item;
    }

    // ---------- 新建、改名、删除 ----------

    private void ShowBoardNameDialog(string heading, string hint, string initial, string okText, Action<string> onOk)
    {
        var body = new StackPanel();
        body.Children.Add(Heading(heading));
        body.Children.Add(Label(hint));
        var box = Ui.Input(initial);
        box.AcceptsReturn = false;
        AutomationProperties.SetAutomationId(box, "BoardNameInput");
        body.Children.Add(Ui.InputField(box));

        void Ok()
        {
            string name = box.Text.Trim();
            if (name.Length == 0) { box.Focus(); return; }
            CloseOverlay();
            onOk(name);
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Ok(); e.Handled = true; }
        };
        body.Children.Add(ButtonRow(
            Ui.Btn(L.T("取消"), CloseOverlay, id: "BoardNameCancel"),
            Ui.Btn(okText, Ok, Accent, "BoardNameOk")));
        ShowOverlay(body, 460, CloseOverlay);
        FocusWhenShown(box, selectAll: true);
    }

    private void NewBoard() => ShowBoardNameDialog(
        L.T("钉一块新木板"), L.T("给它起个名字，比如：生活琐事、读书笔记"), "", L.T("钉上墙"), name =>
        {
            var info = _store.Create(name);
            SwitchTo(info.Id);
        });

    private void RenameBoard(BoardInfo info) => ShowBoardNameDialog(
        L.T("给木板改名"), L.T("新名字"), info.Name, L.T("改好了"), name =>
        {
            _store.Rename(info.Id, name);
            UpdateChrome();
            Toast(L.T($"改名为「{Shorten(name, 12)}」"));
        });

    private void DeleteBoard(BoardInfo info)
    {
        var (notes, sheets, clips) = _store.Counts(info);
        string what = notes + sheets + clips == 0
            ? L.T("这块木板是空的。")
            : L.T($"上面的 {notes} 张便签、{sheets} 张清单和 {clips} 个夹子会一起拿走。");
        ShowConfirm(L.T($"拆下木板「{info.Name}」？"), L.T($"{what}软件里没法撤销，但数据文件会改名保留在数据目录，需要时还能找回。"), L.T("拆下"), () =>
        {
            if (info.Id == _store.Index.CurrentId) SwitchTo(Store.MainId);
            _store.Delete(info.Id);
            UpdateChrome();
            Toast(L.T($"木板「{Shorten(info.Name, 12)}」拆下来了"));
        });
    }

    // ---------- 切换 ----------

    /// <summary>Ctrl+Tab 切到下一块，Ctrl+Shift+Tab 切回上一块。</summary>
    private void SwitchRelative(int step)
    {
        var boards = _store.Index.Boards;
        if (boards.Count < 2) return;
        int index = boards.FindIndex(b => b.Id == _store.Index.CurrentId);
        SwitchTo(boards[((index + step) % boards.Count + boards.Count) % boards.Count].Id, step);
    }

    private void SwitchTo(string id, int? direction = null)
    {
        var boards = _store.Index.Boards;
        int from = boards.FindIndex(b => b.Id == _store.Index.CurrentId);
        int to = boards.FindIndex(b => b.Id == id);
        if (to < 0 || to == from) return;
        int dir = direction ?? (to > from ? 1 : -1);

        FinishSwitchAnimation();
        CancelPull(null);
        CancelLinking(null);
        // 先让正在编辑的文字落盘（失去焦点时保存），再离开这块板
        Keyboard.ClearFocus();
        FlushCameraSave();
        Save();

        var shot = DropEffect.Capture(BoardHost)?.Image;
        double width = BoardHost.ActualWidth, height = BoardHost.ActualHeight;

        // 撤销只对当前板有效，换板后就不再提供
        _toastUndo = null;
        _toastTimer.Stop();
        ToastBox.Visibility = Visibility.Collapsed;

        _store.Switch(id);
        ApplyMaterial();
        LoadCameraForCurrentBoard();
        Rebuild();

        if (shot is not null) AnimateSlide(shot, width, height, dir);
        AnimateSign(_store.Current);
    }

    /// <summary>旧板往一边滑走，新板从另一边滑进来，分几步到位，保持像素游戏的手感。</summary>
    private void AnimateSlide(BitmapSource shot, double width, double height, int dir)
    {
        SwitchShot.Source = shot;
        SwitchShot.Width = width;
        SwitchShot.Height = height;
        SwitchShot.Visibility = Visibility.Visible;

        var oldBoard = new DoubleAnimationUsingKeyFrames();
        var newBoard = new DoubleAnimationUsingKeyFrames();
        for (int i = 0; i < SlideSteps.Length; i++)
        {
            var at = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * SwitchFrameMs));
            oldBoard.KeyFrames.Add(new DiscreteDoubleKeyFrame(-dir * Ui.Snap(SlideSteps[i] * width), at));
            newBoard.KeyFrames.Add(new DiscreteDoubleKeyFrame(dir * Ui.Snap((1 - SlideSteps[i]) * width), at));
        }
        newBoard.Completed += (_, _) => FinishSwitchAnimation();
        ((TranslateTransform)SwitchShot.RenderTransform).BeginAnimation(TranslateTransform.XProperty, oldBoard);
        ((TranslateTransform)BoardHost.RenderTransform).BeginAnimation(TranslateTransform.XProperty, newBoard);
    }

    private void FinishSwitchAnimation()
    {
        var host = (TranslateTransform)BoardHost.RenderTransform;
        host.BeginAnimation(TranslateTransform.XProperty, null);
        host.X = 0;
        var shot = (TranslateTransform)SwitchShot.RenderTransform;
        shot.BeginAnimation(TranslateTransform.XProperty, null);
        SwitchShot.Visibility = Visibility.Collapsed;
        SwitchShot.Source = null;
    }

    /// <summary>新板到位时，写着板名的木牌从上面掉下来，晃一下，停一会儿再收回去。</summary>
    private void AnimateSign(BoardInfo info)
    {
        BoardSignText.Text = info.Name;
        BoardSignPin.Source = BoardPin(info.Color);
        BoardSign.Visibility = Visibility.Visible;

        var y = new DoubleAnimationUsingKeyFrames();
        var opacity = new DoubleAnimationUsingKeyFrames();
        (int Ms, double Y, double O)[] frames =
        {
            (0, -160, 1), (140, -160, 1), (175, -70, 1), (210, 8, 1), (245, -6, 1), (280, 2, 1), (315, 0, 1),
            (1250, 0, 1), (1285, -14, 0.8), (1320, -50, 0.55), (1355, -110, 0.3), (1390, -160, 0),
        };
        foreach (var (ms, value, alpha) in frames)
        {
            var at = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms));
            y.KeyFrames.Add(new DiscreteDoubleKeyFrame(value, at));
            opacity.KeyFrames.Add(new DiscreteDoubleKeyFrame(alpha, at));
        }
        opacity.Completed += (_, _) =>
        {
            // 动画期间又切了一次的话，这次的结束不该把新的木牌收起来
            if (BoardSignText.Text == _store.Current.Name) BoardSign.Visibility = Visibility.Collapsed;
        };
        ((TranslateTransform)BoardSign.RenderTransform).BeginAnimation(TranslateTransform.YProperty, y);
        BoardSign.BeginAnimation(OpacityProperty, opacity);
    }
}
