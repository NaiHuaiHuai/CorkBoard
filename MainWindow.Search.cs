using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CorkBoard;

/// <summary>搜索：跨所有木板找便签、清单、夹子里的页、图片说明和抽屉里的清单，点结果跳过去并闪一下。</summary>
public partial class MainWindow
{
    private enum HitKind { Note, Sheet, Item, Clip, Page, Photo, Drawer }

    private sealed record SearchHit(string BoardId, string BoardName, HitKind Kind, string TargetId, int Page, string Title, string Detail);

    private static string KindLabel(HitKind kind) => kind switch
    {
        HitKind.Note => L.T("便签"),
        HitKind.Sheet => L.T("清单"),
        HitKind.Item => L.T("清单条目"),
        HitKind.Clip => L.T("夹子"),
        HitKind.Page => L.T("夹子里"),
        HitKind.Photo => L.T("图片"),
        _ => L.T("抽屉里"),
    };

    private List<SearchHit> Find(string query)
    {
        var hits = new List<SearchHit>();
        if (query.Length == 0) return hits;
        bool Has(string? text) => text?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

        // 当前木板排在最前面
        var boards = _store.Index.Boards.OrderBy(b => b.Id == _store.Index.CurrentId ? 0 : 1).ToList();
        foreach (var info in boards)
        {
            var data = _store.Peek(info);
            void Add(HitKind kind, string id, string title, string detail = "", int page = 0) =>
                hits.Add(new SearchHit(info.Id, info.Name, kind, id, page, title, detail));

            foreach (var note in data.Inbox.Where(n => Has(n.Text))) Add(HitKind.Note, note.Id, note.Text);
            foreach (var sheet in data.Sheets)
            {
                if (Has(sheet.Title)) Add(HitKind.Sheet, sheet.Id, sheet.Title, L.T($"{sheet.Items.Count} 条"));
                foreach (var item in sheet.Items.Where(i => Has(i.Text) || Has(i.Detail) || Has(i.Code)))
                    Add(HitKind.Item, sheet.Id, item.Text, L.T($"在「{sheet.Title}」里"));
            }
            foreach (var clip in data.Clips)
            {
                if (Has(clip.Title)) Add(HitKind.Clip, clip.Id, clip.Title, L.T($"{clip.Notes.Count} 张"));
                for (int i = 0; i < clip.Notes.Count; i++)
                    if (Has(clip.Notes[i].Text))
                        Add(HitKind.Page, clip.Id, clip.Notes[i].Text, L.T($"「{clip.Title}」第 {i + 1} 页{(clip.Notes[i].Image is null ? "" : L.T("（图片）"))}"), i);
            }
            foreach (var photo in (data.Photos ?? new()).Where(p => Has(p.Caption))) Add(HitKind.Photo, photo.Id, photo.Caption);
            foreach (var sheet in data.Drawer ?? new())
            {
                if (Has(sheet.Title) || sheet.Items.Any(i => Has(i.Text) || Has(i.Detail)))
                    Add(HitKind.Drawer, sheet.Id, sheet.Title, L.T($"收于 {sheet.StoredAt:MM-dd}"));
            }
            if (hits.Count >= 80) break;
        }
        return hits.Take(80).ToList();
    }

    private void ShowSearch()
    {
        CancelPull(null);
        var body = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var close = Ui.Btn("×", CloseOverlay, Pixel.Brush(0xE08A74), "SearchClose");
        close.Width = 40;
        close.Padding = new Thickness(0, 5, 0, 7);
        close.Margin = new Thickness(10, 0, 0, 0);
        AutomationProperties.SetName(close, L.T("关闭"));
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);

        var hint = Ui.Text(_store.Index.Boards.Count > 1 ? L.T("搜所有木板上的便签、清单、夹子、图片说明…") : L.T("搜便签、清单、夹子、图片说明…"), Pixel.Muted, wrap: false);
        hint.IsHitTestVisible = false;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(4, 0, 0, 0);
        var box = Ui.Input();
        box.AcceptsReturn = false;
        box.TextWrapping = TextWrapping.NoWrap;
        AutomationProperties.SetAutomationId(box, "SearchBox");
        // 提示文字叠在输入框的纸边里
        var field = Ui.InputField(box);
        var inputHost = new Grid();
        inputHost.Children.Add(field);
        hint.Margin = new Thickness(12, 0, 0, 0);
        inputHost.Children.Add(hint);
        head.Children.Add(inputHost);
        body.Children.Add(head);

        var count = Ui.Text("", Pixel.Muted, wrap: false);
        AutomationProperties.SetAutomationId(count, "SearchCount");
        body.Children.Add(count);
        var list = new StackPanel { Margin = new Thickness(0, 8, 6, 0) };
        var scroll = new ScrollViewer
        {
            Content = list,
            Height = Math.Max(240, ActualHeight - 300),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        };
        body.Children.Add(scroll);

        List<SearchHit> hits = new();
        int selected = 0;

        void Select(int index)
        {
            if (hits.Count == 0) return;
            selected = Math.Clamp(index, 0, hits.Count - 1);
            for (int i = 0; i < list.Children.Count; i++)
                if (list.Children[i] is Button row) row.Background = i == selected ? Pixel.Brush(0xF7E27A) : Brushes.Transparent;
            if (list.Children[selected] is FrameworkElement current) current.BringIntoView();
        }

        void Refresh()
        {
            string query = box.Text.Trim();
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            hits = Find(query);
            list.Children.Clear();
            count.Text = query.Length == 0 ? "" : hits.Count == 0 ? L.T("没找到") : hits.Count >= 80 ? L.T("找到很多，只列出前 80 个") : L.T($"找到 {hits.Count} 个");
            for (int i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                int index = i;
                var row = new Button
                {
                    Style = Ui.Style("BareBtn"),
                    Padding = new Thickness(8, 6, 8, 8),
                    Cursor = Cursors.Hand,
                    Background = Brushes.Transparent,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Focusable = false,
                };
                AutomationProperties.SetAutomationId(row, $"SearchHit{i}");
                AutomationProperties.SetName(row, L.T($"{KindLabel(hit.Kind)}：{hit.Title}"));
                // 按钮的内容默认居中，给定宽度让文字靠左排
                var stack = new StackPanel { Width = 560 };
                var title = Ui.Text(hit.Title.ReplaceLineEndings(" "), wrap: false);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                stack.Children.Add(title);
                var where = new List<string> { KindLabel(hit.Kind) };
                if (hit.Detail.Length > 0) where.Add(hit.Detail);
                if (_store.Index.Boards.Count > 1) where.Add(L.T($"木板「{hit.BoardName}」"));
                var sub = Ui.Text(string.Join(" · ", where), Pixel.Muted, wrap: false);
                sub.TextTrimming = TextTrimming.CharacterEllipsis;
                stack.Children.Add(sub);
                row.Content = stack;
                row.MouseEnter += (_, _) => Select(index);
                row.Click += (_, _) => OpenHit(hit);
                list.Children.Add(row);
            }
            Select(0);
        }

        box.TextChanged += (_, _) => Refresh();
        Refresh();
        ShowOverlay(body, 640, CloseOverlay);
        _overlayKey = key =>
        {
            switch (key)
            {
                case Key.Down: Select(selected + 1); return true;
                case Key.Up: Select(selected - 1); return true;
                case Key.Enter when hits.Count > 0: OpenHit(hits[selected]); return true;
                default: return false;
            }
        };
        FocusWhenShown(box);
    }

    private void OpenHit(SearchHit hit)
    {
        CloseOverlay();
        bool switched = hit.BoardId != _store.Index.CurrentId;
        if (switched) SwitchTo(hit.BoardId);

        // 换板有动画：等新板排好再找
        Dispatcher.BeginInvoke(() =>
        {
            switch (hit.Kind)
            {
                case HitKind.Note:
                    RevealWhere<NoteView>(v => v.Note.Id == hit.TargetId);
                    break;
                case HitKind.Sheet:
                case HitKind.Item:
                    RevealWhere<SheetView>(v => v.Sheet.Id == hit.TargetId);
                    break;
                case HitKind.Clip:
                    RevealWhere<ClipView>(v => v.Model.Id == hit.TargetId);
                    break;
                case HitKind.Page:
                    if (Data.Clips.FirstOrDefault(c => c.Id == hit.TargetId) is { } clip) ShowClipViewer(clip, hit.Page);
                    break;
                case HitKind.Photo:
                    RevealWhere<PhotoView>(v => v.Photo.Id == hit.TargetId);
                    break;
                case HitKind.Drawer:
                    ShowDrawer(hit.TargetId);
                    break;
            }
        }, switched ? DispatcherPriority.ApplicationIdle : DispatcherPriority.Loaded);
    }

    private void RevealWhere<T>(Func<T, bool> match) where T : FrameworkElement
    {
        if (BoardCanvas.Children.OfType<T>().FirstOrDefault(match) is { } view) Reveal(view);
    }

    /// <summary>滚到这个东西，提到最上层，再用一圈黄框闪几下（一跳一跳的，不做平滑渐变）。</summary>
    private void Reveal(FrameworkElement view)
    {
        BringToFront(view);
        BoardCanvas.UpdateLayout();
        double x = Canvas.GetLeft(view), y = Canvas.GetTop(view);
        double w = view.ActualWidth, h = view.ActualHeight;
        Scroller.ScrollToHorizontalOffset(Math.Max(0, x + w / 2 - Scroller.ViewportWidth / 2));
        Scroller.ScrollToVerticalOffset(Math.Max(0, y + h / 2 - Scroller.ViewportHeight / 2));

        var ring = new Border
        {
            BorderBrush = Pixel.Brush(0xF7D154),
            BorderThickness = new Thickness(4),
            Width = w + 16,
            Height = h + 16,
            IsHitTestVisible = false,
            Child = new Border { BorderBrush = Pixel.Brush(0x2B1B10), BorderThickness = new Thickness(2) },
        };
        AutomationProperties.SetAutomationId(ring, "RevealRing");
        Canvas.SetLeft(ring, x - 8);
        Canvas.SetTop(ring, y - 8);
        Panel.SetZIndex(ring, int.MaxValue);
        BoardCanvas.Children.Add(ring);

        var blink = new DoubleAnimationUsingKeyFrames();
        for (int i = 0; i < 8; i++)
            blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(i % 2 == 0 ? 1 : 0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 160))));
        blink.Completed += (_, _) => BoardCanvas.Children.Remove(ring);
        ring.BeginAnimation(OpacityProperty, blink);
    }
}
