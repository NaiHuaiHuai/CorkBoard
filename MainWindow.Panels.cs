using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CorkBoard;

/// <summary>叠在板面上的纸张面板：整理、预览、确认、设置。</summary>
public partial class MainWindow
{
    private string _lastRequest = "";
    private Action? _escapeOverlay;
    private Func<Key, bool>? _overlayKey;
    private bool _capturingHotkey;

    private static readonly Brush Accent = Pixel.Brush(0xE8A84A);

    private void ShowOverlay(FrameworkElement body, double width, Action? onEscape)
    {
        var sheet = new Grid { Width = width };
        sheet.Children.Add(new PixelFrame { Fill = Pixel.Paper, ShadowDepth = 4, Holes = true, Speckle = true });
        var pin = Ui.Sprite(Pixel.Pin("bug"));
        pin.HorizontalAlignment = HorizontalAlignment.Center;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(0, 2, 8, 0);
        sheet.Children.Add(pin);
        body.Margin = new Thickness(26, 30, 34, 28);
        sheet.Children.Add(body);

        ShowRawOverlay(sheet, onEscape, null);
    }

    private void ShowRawOverlay(FrameworkElement content, Action? onEscape, Func<Key, bool>? onKey)
    {
        OverlayContent.Content = content;
        Overlay.Visibility = Visibility.Visible;
        _escapeOverlay = onEscape;
        _overlayKey = onKey;
    }

    /// <summary>
    /// 面板里的输入框要等面板真正显示出来才拿得到焦点（刚建好时还不在窗口上，直接 Focus 会失败，
    /// 结果得先用鼠标点一下才能打字）。所以排到界面加载完以后再聚焦。
    /// </summary>
    private void FocusWhenShown(TextBox box, bool selectAll = false)
    {
        void Go()
        {
            if (!box.IsVisible) return;
            if (!IsActive) Activate();
            box.Focus();
            Keyboard.Focus(box);
            if (selectAll) box.SelectAll();
            else box.CaretIndex = box.Text.Length;
        }
        Dispatcher.BeginInvoke(Go, DispatcherPriority.Loaded);
    }

    private void CloseOverlay()
    {
        Overlay.Visibility = Visibility.Collapsed;
        OverlayContent.Content = null;
        _escapeOverlay = null;
        _overlayKey = null;
        // 面板里获得焦点的控件刚被拿掉，焦点还给窗口，快捷键才能马上接着用
        if (IsActive) Keyboard.Focus(this);
    }

    private static StackPanel ButtonRow(params UIElement[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var b in buttons)
        {
            if (b is FrameworkElement f) f.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(b);
        }
        return row;
    }

    private static TextBlock Heading(string text)
    {
        var t = Ui.Text(text, size: 24);
        t.Margin = new Thickness(0, 0, 0, 10);
        return t;
    }

    private static TextBlock Label(string text)
    {
        var t = Ui.Text(text, Pixel.Muted);
        t.Margin = new Thickness(0, 10, 0, 4);
        return t;
    }

    public void ShowConfirm(string title, string message, string yes, Action onYes, Action? onNo = null)
    {
        void No()
        {
            CloseOverlay();
            onNo?.Invoke();
        }
        var body = new StackPanel();
        body.Children.Add(Heading(title));
        body.Children.Add(Ui.Text(message));
        body.Children.Add(ButtonRow(
            Ui.Btn("算了", No, id: "ConfirmNo"),
            Ui.Btn(yes, () => { CloseOverlay(); onYes(); }, Pixel.Brush(0xE08A74), "ConfirmYes")));
        ShowOverlay(body, 460, No);
    }

    // ---------- 第 0 步：选择整理什么 ----------

    private Clip? _organizeClip;
    private Action? _organizeBack;
    private List<Note> _organizeSource = new();

    /// <summary>散落便签和夹子都有才问；只有一种时直接进入下一步。</summary>
    private void StartOrganize()
    {
        _lastRequest = "";
        var clips = Data.Clips.Where(c => c.SendableNotes().Count > 0).ToList();
        bool hasLoose = Data.Inbox.Count > 0;

        if (hasLoose && clips.Count > 0) ShowOrganizeChoice();
        else if (hasLoose) BeginLoose(null);
        else if (clips.Count > 0) BeginClips(null);
    }

    private void BeginLoose(Action? back)
    {
        _organizeClip = null;
        _organizeBack = back;
        ShowOrganizeRequest("");
    }

    private void BeginClips(Action? back)
    {
        var clips = Data.Clips.Where(c => c.SendableNotes().Count > 0).ToList();
        if (clips.Count == 1) BeginClip(clips[0], back);
        else ShowClipPicker(clips, back);
    }

    private void BeginClip(Clip clip, Action? back)
    {
        _organizeClip = clip;
        _organizeBack = back;
        ShowOrganizeRequest("");
    }

    private void ShowOrganizeChoice()
    {
        int clipCount = Data.Clips.Count(c => c.SendableNotes().Count > 0);
        var body = new StackPanel();
        body.Children.Add(Heading("这次整理什么？"));

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var loose = ChoiceButton(Pixel.Sprite(Pixel.AppIconRows), "整理散落便签", $"板上有 {Data.Inbox.Count} 张", "ChoiceLoose",
            () => BeginLoose(ShowOrganizeChoice));
        var clip = ChoiceButton(Pixel.ClipSprite(0), "整理夹子", $"有 {clipCount} 个夹子", "ChoiceClip",
            () => BeginClips(ShowOrganizeChoice));
        Grid.SetColumn(clip, 2);
        row.Children.Add(loose);
        row.Children.Add(clip);
        body.Children.Add(row);

        body.Children.Add(ButtonRow(Ui.Btn("取消", CloseOverlay, id: "ChoiceCancel")));
        ShowOverlay(body, 560, CloseOverlay);
    }

    private static Button ChoiceButton(System.Windows.Media.Imaging.BitmapSource icon, string title, string detail, string id, Action onClick)
    {
        var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var image = Ui.Sprite(icon);
        image.Margin = new Thickness(0, 4, 0, 10);
        image.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(new Border { Height = 36, Child = image });
        var head = Ui.Text(title, wrap: false);
        head.HorizontalAlignment = HorizontalAlignment.Center;
        content.Children.Add(head);
        var sub = Ui.Text(detail, Pixel.Muted, wrap: false);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        sub.Margin = new Thickness(0, 4, 0, 4);
        content.Children.Add(sub);

        var button = Ui.Btn("", onClick, id: id);
        button.Content = content;
        button.Padding = new Thickness(12, 14, 14, 14);
        AutomationProperties.SetName(button, title);
        return button;
    }

    private void ShowClipPicker(List<Clip> clips, Action? back)
    {
        var body = new DockPanel();
        var heading = Heading("整理哪个夹子？");
        DockPanel.SetDock(heading, Dock.Top);
        body.Children.Add(heading);

        var buttons = new List<UIElement>();
        if (back is not null) buttons.Add(Ui.Btn("返回", back, id: "PickerBack"));
        buttons.Add(Ui.Btn("取消", CloseOverlay, id: "PickerCancel"));
        var buttonRow = ButtonRow(buttons.ToArray());
        DockPanel.SetDock(buttonRow, Dock.Bottom);
        body.Children.Add(buttonRow);

        var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        for (int i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            var pages = clip.SendableNotes();
            int fresh = pages.Count(n => n.OrganizedAt is null);
            string state = fresh == pages.Count ? $"{fresh} 张" : fresh > 0 ? $"{fresh} 张新便签 / 共 {pages.Count} 张" : $"{pages.Count} 张都整理过";

            var line = new Grid { Width = 460 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sprite = Ui.Sprite(Pixel.ClipSprite(clip.Color));
            sprite.Margin = new Thickness(0, 0, 12, 0);
            sprite.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(sprite);
            var name = Ui.Text(clip.Title, wrap: false);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1);
            line.Children.Add(name);
            var count = Ui.Text(state, Pixel.Muted, wrap: false);
            count.Margin = new Thickness(12, 0, 0, 0);
            count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(count, 2);
            line.Children.Add(count);

            var pick = Ui.Btn("", () => BeginClip(clip, () => ShowClipPicker(clips, back)), id: $"ClipPick{i}");
            pick.Content = line;
            pick.Margin = new Thickness(0, 0, 0, 8);
            AutomationProperties.SetName(pick, clip.Title);
            list.Children.Add(pick);
        }
        body.Children.Add(new ScrollViewer
        {
            Content = list,
            MaxHeight = 380,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        });
        ShowOverlay(body, 580, CloseOverlay);
    }

    /// <summary>这次实际要发送的便签。夹子优先发还没整理过的；全整理过时才重新发送全部。</summary>
    private List<Note> CurrentSource()
    {
        if (_organizeClip is null) return Data.Inbox.ToList();
        var pages = _organizeClip.SendableNotes();
        var fresh = pages.Where(n => n.OrganizedAt is null).ToList();
        return fresh.Count > 0 ? fresh : pages;
    }

    // ---------- 第 1 步：写要求 ----------

    private void ShowOrganizeRequest(string request)
    {
        var source = CurrentSource();
        var body = new StackPanel();
        if (_organizeClip is { } clip)
        {
            body.Children.Add(Heading($"整理夹子「{clip.Title}」"));
            var pages = clip.SendableNotes();
            bool allDone = pages.All(n => n.OrganizedAt is not null);
            string scope = allDone
                ? $"这 {source.Count} 张都整理过了，再整理一次会全部重新发送，并生成一张新清单。"
                : source.Count < pages.Count
                    ? $"这次只发送没整理过的 {source.Count} 张（夹子里共 {pages.Count} 张）。"
                    : $"这次会发送夹子里的 {source.Count} 张便签。";
            if (pages.Count < clip.Notes.Count) scope += "图片本身不会发送，没写说明的图片页会跳过。";
            body.Children.Add(Ui.Text($"{scope}结果是新的清单，不会并入之前的，确认后才会贴到板上。便签会继续留在夹子里。"));
        }
        else
        {
            body.Children.Add(Heading("整理散落便签"));
            body.Children.Add(Ui.Text($"这次会把板上散落的 {source.Count} 张便签发出去，夹子里的不会发送。结果是新的清单，不会并入之前的，确认后才会贴到板上。"));
        }

        body.Children.Add(Label("这次的要求（可以不填）"));
        var requestBox = Ui.Input(request, multiline: true);
        AutomationProperties.SetAutomationId(requestBox, "RequestInput");
        body.Children.Add(Ui.InputField(requestBox, 56));

        body.Children.Add(Label("长期规则（每次都生效，比如：提到登录的都算「账号」项目）"));
        var rulesBox = Ui.Input(Settings.Rules, multiline: true);
        AutomationProperties.SetAutomationId(rulesBox, "RulesInput");
        body.Children.Add(Ui.InputField(rulesBox, 56));

        // 明确写出便签会发给谁，并且可以当场换
        var aiRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var changeAi = Ui.Btn("换一个 AI", () =>
        {
            Settings.Rules = rulesBox.Text.Trim();
            Save();
            string keep = requestBox.Text;
            ShowAiSettings(() => ShowOrganizeRequest(keep));
        }, id: "RequestChangeAi");
        DockPanel.SetDock(changeAi, Dock.Right);
        aiRow.Children.Add(changeAi);
        var aiNow = Ui.Text($"发送给：{AiService.Describe(Settings)}");
        aiNow.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(aiNow, "RequestAi");
        aiRow.Children.Add(aiNow);
        body.Children.Add(aiRow);

        var buttons = new List<UIElement>();
        if (_organizeBack is { } back) buttons.Add(Ui.Btn("返回", back, id: "RequestBack"));
        buttons.Add(Ui.Btn("取消", CloseOverlay, id: "RequestCancel"));
        buttons.Add(Ui.Btn("开始整理", () =>
        {
            Settings.Rules = rulesBox.Text.Trim();
            Save();
            _lastRequest = requestBox.Text;
            _ = RunOrganizeAsync(_lastRequest);
        }, Accent, "RequestStart"));
        body.Children.Add(ButtonRow(buttons.ToArray()));
        ShowOverlay(body, 560, CloseOverlay);
        FocusWhenShown(requestBox);
    }

    // ---------- 第 2 步：运行 ----------

    private async Task RunOrganizeAsync(string request)
    {
        string name = AiName;
        using var cancel = new CancellationTokenSource();
        var line = Ui.Text($"{name} 正在读你的便签");
        AutomationProperties.SetAutomationId(line, "RunningText");
        var body = new StackPanel();
        body.Children.Add(Heading("整理中"));
        body.Children.Add(line);
        body.Children.Add(ButtonRow(Ui.Btn("取消", () => cancel.Cancel(), id: "RunCancel")));
        ShowOverlay(body, 460, null);

        int tick = 0;
        var started = DateTime.Now;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            tick = (tick + 1) % 4;
            line.Text = $"{name} 正在读你的便签{new string('.', tick)}  {(int)(DateTime.Now - started).TotalSeconds} 秒";
        };
        timer.Start();

        try
        {
            // 发送前定下这一批：等待期间新贴的便签不算在内
            _organizeSource = CurrentSource();
            string prompt = Organizer.BuildPrompt(Settings, _organizeSource, request, _organizeClip?.Title);
            string result = await AiService.RunAsync(Settings, _store.Keys, prompt, Organizer.Schema, cancel.Token);
            var proposal = Organizer.Parse(result, Data, _organizeSource);
            ShowPreview(proposal);
        }
        catch (OperationCanceledException)
        {
            ShowOrganizeRequest(request);
        }
        catch (AiException ex)
        {
            ShowOrganizeError(ex);
        }
        finally
        {
            timer.Stop();
        }
    }

    private void ShowOrganizeError(AiException error)
    {
        bool needLogin = error.NotLoggedIn;
        var body = new StackPanel();
        body.Children.Add(Heading(needLogin ? $"需要先登录 {AiName}" : "整理没有成功"));
        var message = Ui.Text(needLogin
            ? $"{AiName} 的命令行工具还没登录。点下面的按钮，在弹出的窗口里登录一次就好，以后不用再登。也可以换用其他 AI。"
            : error.Message);
        AutomationProperties.SetAutomationId(message, "ErrorMessage");
        body.Children.Add(message);
        var safe = Ui.Text("你的便签都还在，没有任何改动。", Pixel.Muted);
        safe.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(safe);

        var buttons = new List<UIElement> { Ui.Btn("关闭", CloseOverlay, id: "ErrorClose") };
        if (needLogin && AiService.LoginExe(Settings) is { } exe)
            buttons.Add(Ui.Btn("去登录", () => AiService.OpenLogin(Settings, exe), Accent, "ErrorLogin"));
        if (needLogin || error.NeedsSetup)
            buttons.Add(Ui.Btn("AI 设置", () => ShowAiSettings(() => ShowOrganizeRequest(_lastRequest)), Accent, "ErrorSetup"));
        buttons.Add(Ui.Btn("再试一次", () => ShowOrganizeRequest(_lastRequest), id: "ErrorRetry"));
        body.Children.Add(ButtonRow(buttons.ToArray()));
        ShowOverlay(body, 520, CloseOverlay);
    }

    // ---------- 第 3 步：预览并确认 ----------

    private void ShowPreview(Proposal proposal)
    {
        var body = new DockPanel { LastChildFill = true };

        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(Heading("看看这样行不行"));
        if (proposal.Summary.Length > 0)
        {
            var summary = Ui.Text(proposal.Summary);
            summary.Margin = new Thickness(0, 0, 0, 8);
            AutomationProperties.SetAutomationId(summary, "PreviewSummary");
            top.Children.Add(summary);
        }
        body.Children.Add(top);

        Button confirm = Ui.Btn("", () => { }, Accent, "PreviewConfirm");
        void UpdateConfirm()
        {
            int n = proposal.Items.Count(i => i.Accepted);
            confirm.Content = $"确认贴上 ({n} 条)";
            confirm.IsEnabled = n > 0 || proposal.Skipped.Count > 0;
        }
        confirm.Click += (_, _) =>
        {
            var record = Organizer.Apply(Data, proposal, _organizeClip);
            Save();
            CloseOverlay();
            Rebuild();
            Toast(_organizeClip is null
                ? $"贴上了 {record.AddedItemIds.Count} 条，{record.ArchivedNoteIds.Count} 张便签已归档"
                : $"贴上了 {record.AddedItemIds.Count} 条，便签还留在夹子里");
        };
        UpdateConfirm();

        var buttons = ButtonRow(
            Ui.Btn("放弃", CloseOverlay, id: "PreviewDiscard"),
            Ui.Btn("改要求重来", () => ShowOrganizeRequest(_lastRequest), id: "PreviewRetry"),
            confirm);
        DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(buttons);

        var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var groups = new StackPanel();
        list.Children.Add(groups);

        // 整理出好几张清单时：可以分开贴，也可以合成一张（每张变成里面的一个大标题）
        var sheetsWithItems = proposal.Sheets.Where(sh => proposal.Items.Any(i => i.SheetKey == sh.Key)).ToList();
        void RenderGroups()
        {
            groups.Children.Clear();
            if (proposal.Merge && sheetsWithItems.Count > 1)
            {
                var plan = Organizer.PlanMerge(proposal, _organizeClip?.Title);
                groups.Children.Add(PreviewHeader(new ProposedSheet { Title = plan.Title, Kind = plan.Kind }));
                foreach (var sheet in sheetsWithItems)
                {
                    groups.Children.Add(PreviewSection(plan.Sections.GetValueOrDefault(sheet.Key, sheet.Title), sheet.Kind));
                    foreach (var item in proposal.Items.Where(i => i.SheetKey == sheet.Key)) groups.Children.Add(PreviewRow(item, UpdateConfirm));
                }
                return;
            }
            foreach (var sheet in sheetsWithItems)
            {
                groups.Children.Add(PreviewHeader(sheet));
                foreach (var item in proposal.Items.Where(i => i.SheetKey == sheet.Key)) groups.Children.Add(PreviewRow(item, UpdateConfirm));
            }
        }
        if (sheetsWithItems.Count > 1)
        {
            var choice = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var label = Ui.Text("贴法：", Pixel.Muted, wrap: false);
            label.VerticalAlignment = VerticalAlignment.Center;
            choice.Children.Add(label);
            var split = Ui.Btn($"分成 {sheetsWithItems.Count} 张清单", () => { }, id: "PreviewSplit");
            var merge = Ui.Btn($"合成一张（{sheetsWithItems.Count} 个大标题）", () => { }, id: "PreviewMerge");
            merge.Margin = new Thickness(8, 0, 0, 0);
            void Mark()
            {
                split.Background = proposal.Merge ? Pixel.Paper : Accent;
                merge.Background = proposal.Merge ? Accent : Pixel.Paper;
                AutomationProperties.SetItemStatus(split, proposal.Merge ? "" : "selected");
                AutomationProperties.SetItemStatus(merge, proposal.Merge ? "selected" : "");
            }
            split.Click += (_, _) => { proposal.Merge = false; Mark(); RenderGroups(); };
            merge.Click += (_, _) => { proposal.Merge = true; Mark(); RenderGroups(); };
            choice.Children.Add(split);
            choice.Children.Add(merge);
            Mark();
            top.Children.Add(choice);
        }
        RenderGroups();

        if (proposal.Skipped.Count > 0)
        {
            list.Children.Add(Label(_organizeClip is null
                ? $"{AiName} 认为这些没有可整理的内容，不新增，便签会归档："
                : $"{AiName} 认为这些没有可整理的内容，不新增，便签会标记为已整理："));
            foreach (var skip in proposal.Skipped)
                list.Children.Add(Ui.Text($"· {NoteExcerpt(skip.NoteId)}  ({skip.Reason})", Pixel.Muted));
        }
        if (proposal.UnhandledNoteIds.Count > 0)
        {
            var warn = Label(_organizeClip is null
                ? $"{AiName} 没有处理这些便签，它们继续留在板上："
                : $"{AiName} 没有处理这些便签，下次整理这个夹子时还会发送：");
            warn.Foreground = Pixel.Red;
            list.Children.Add(warn);
            foreach (string id in proposal.UnhandledNoteIds)
                list.Children.Add(Ui.Text($"· {NoteExcerpt(id)}", Pixel.Muted));
        }

        body.Children.Add(new ScrollViewer
        {
            Content = list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        });

        body.Height = Math.Min(ActualHeight - 140, 620);
        ShowOverlay(body, 660, null);
    }

    private FrameworkElement PreviewHeader(ProposedSheet sheet)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 6) };
        var icon = Ui.Sprite(Pixel.KindIcon(sheet.Kind));
        icon.Margin = new Thickness(0, 0, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(icon);
        head.Children.Add(Ui.Text(sheet.Title, size: 24, wrap: false));
        var tag = Ui.Chip("新清单", Pixel.KindBrush(sheet.Kind));
        tag.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(tag);
        return head;
    }

    /// <summary>合成一张时，预览里每段前面的大标题：和板上清单里的样子一致。</summary>
    private static FrameworkElement PreviewSection(string name, string kind)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        var bar = new Border { Width = 6, Background = Pixel.KindBrush(kind), Margin = new Thickness(0, 4, 10, 4) };
        DockPanel.SetDock(bar, Dock.Left);
        row.Children.Add(bar);
        var text = Ui.Text(name, size: 24);
        AutomationProperties.SetAutomationId(text, "PreviewSection");
        row.Children.Add(text);
        return row;
    }

    private FrameworkElement PreviewRow(ProposedItem item, Action changed)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        row.ColumnDefinitions.Add(new ColumnDefinition());

        var image = Ui.Sprite(Pixel.CheckDone);
        var check = new Button
        {
            Style = Ui.Style("BareBtn"),
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = image,
            Margin = new Thickness(0, 1, 0, 0),
        };
        AutomationProperties.SetName(check, $"采用：{item.Text}");
        row.Children.Add(check);

        var text = new StackPanel();
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var title = Ui.Text(item.Text);
        text.Children.Add(title);
        var chips = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        if (item.Priority == "high") chips.Children.Add(Ui.Chip("高优先级", Pixel.Red));
        if (item.Priority == "low") chips.Children.Add(Ui.Chip("不急", Pixel.Muted));
        if (item.Project.Length > 0) chips.Children.Add(Ui.Chip(item.Project, Pixel.Brush(0xDCCBA8), Pixel.Ink));
        if (chips.Children.Count > 0) text.Children.Add(chips);
        if (item.Detail.Length > 0) text.Children.Add(Ui.Text(item.Detail, Pixel.Muted));
        if (item.Code.Length > 0) text.Children.Add(Ui.CodeBlock(item.Code));

        string sources = string.Join("；", item.SourceNoteIds.Select(id => Shorten(NoteExcerpt(id), 24)));
        if (sources.Length > 0)
        {
            var from = Ui.Text($"来自：{sources}", Pixel.Muted);
            from.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(from);
        }

        check.Click += (_, _) =>
        {
            item.Accepted = !item.Accepted;
            image.Source = item.Accepted ? Pixel.CheckDone : Pixel.CheckEmpty;
            text.Opacity = item.Accepted ? 1 : 0.45;
            changed();
        };
        return row;
    }

    private string NoteExcerpt(string id)
    {
        var note = _organizeSource.FirstOrDefault(n => n.Id == id);
        return note is null ? id : Shorten(note.Text, 40);
    }

    // ---------- 设置 ----------

    private void ShowSettings()
    {
        var body = new StackPanel();
        body.Children.Add(Heading("设置"));

        body.Children.Add(Label("整理便签用的 AI"));
        var aiRow = new DockPanel();
        var changeAi = Ui.Btn("更换", () => ShowAiSettings(ShowSettings), Accent, "SettingsAi");
        DockPanel.SetDock(changeAi, Dock.Right);
        aiRow.Children.Add(changeAi);
        var aiNow = Ui.Text(AiService.Describe(Settings));
        aiNow.VerticalAlignment = VerticalAlignment.Center;
        aiRow.Children.Add(aiNow);
        body.Children.Add(aiRow);

        body.Children.Add(Label("快捷键"));
        var keyRow = new DockPanel();
        var editKeys = Ui.Btn("修改", () => ShowShortcutSettings(ShowSettings), id: "SettingsShortcuts");
        DockPanel.SetDock(editKeys, Dock.Right);
        keyRow.Children.Add(editKeys);
        var app = (App)Application.Current;
        var busy = Shortcuts.All.Where(d => !app.IsActive(d.Id)).ToList();
        var keyNow = Ui.Text(busy.Count > 0
            ? $"{string.Join("、", busy.Select(d => d.Name))} 的快捷键被其他软件占用了"
            : $"记便签 {Shortcuts.Label(Shortcuts.QuickNote)}，截图 {Shortcuts.Label(Shortcuts.Capture)}，搜索 {Shortcuts.Label(Shortcuts.Search)}…",
            busy.Count > 0 ? Pixel.Red : Pixel.Ink);
        keyNow.VerticalAlignment = VerticalAlignment.Center;
        keyRow.Children.Add(keyNow);
        body.Children.Add(keyRow);

        body.Children.Add(Label("备份"));
        var backupRow = new DockPanel();
        var manage = Ui.Btn("备份和恢复", () => ShowBackups(ShowSettings), id: "SettingsBackups");
        DockPanel.SetDock(manage, Dock.Right);
        backupRow.Children.Add(manage);
        var latest = Backups.List(_store.Dir).FirstOrDefault();
        var backupNow = Ui.Text(latest is null ? "还没有备份。每天第一次打开时会自动备份一次。" : $"最近一次：{latest.At:MM-dd HH:mm}，每天自动备份，保留最近 {Backups.Keep} 份");
        backupNow.VerticalAlignment = VerticalAlignment.Center;
        backupRow.Children.Add(backupNow);
        body.Children.Add(backupRow);

        body.Children.Add(Label("新手教程"));
        var tourRow = new DockPanel();
        var tour = Ui.Btn("再看一遍", () => { CloseOverlay(); ShowTutorial(); }, id: "SettingsTutorial");
        DockPanel.SetDock(tour, Dock.Right);
        tourRow.Children.Add(tour);
        var tourNow = Ui.Text(Settings.TutorialOff == true ? "已设为不再自动显示。" : "每次打开软件都会显示，在教程最后勾「不再显示」就不会了。");
        tourNow.VerticalAlignment = VerticalAlignment.Center;
        tourRow.Children.Add(tourNow);
        body.Children.Add(tourRow);

        body.Children.Add(Label("数据位置"));
        body.Children.Add(Ui.Text(Path.Combine(_store.Dir, "board.json")));

        body.Children.Add(ButtonRow(Ui.Btn("关闭", CloseOverlay, id: "SettingsClose")));
        ShowOverlay(body, 620, CloseOverlay);
    }
}
