using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CorkBoard;

/// <summary>夹子：新建、把便签夹上去、写字板式的翻页查看。</summary>
public partial class MainWindow
{
    private static readonly Brush WoodLight = Pixel.Brush(0xFFE9C4);
    private ClipView? _dropTarget;

    // ---------- 拖放 ----------

    /// <summary>鼠标所在位置的夹子。边缘放宽一点，松手时不用瞄得太准。</summary>
    private ClipView? ClipAt(Point p)
    {
        foreach (var view in BoardCanvas.Children.OfType<ClipView>())
        {
            var rect = new Rect(Canvas.GetLeft(view), Canvas.GetTop(view), view.ActualWidth, view.ActualHeight);
            rect.Inflate(8, 8);
            if (rect.Contains(p)) return view;
        }
        return null;
    }

    private void HighlightDrop(ClipView? view)
    {
        if (_dropTarget == view) return;
        _dropTarget?.SetDropTarget(false);
        _dropTarget = view;
        _dropTarget?.SetDropTarget(true);
    }

    private void AttachNote(Note note, Clip clip)
    {
        Data.Inbox.Remove(note);
        note.X = -1;
        note.Y = -1;
        clip.Notes.Add(note);
        RedirectNodeLinks(note.Id, clip.Id);
        _dropTarget = null;
        Save();
        Rebuild();
        Toast(L.T($"夹到「{clip.Title}」了，现在共 {clip.Notes.Count} 张"));
    }

    /// <summary>相片拖到夹子上：变成夹子里的一页图片，说明和大小都记着，取下时原样还原。</summary>
    private void AttachPhoto(Photo photo, Clip clip)
    {
        Photos.Remove(photo);
        if (Photos.Count == 0) Data.Photos = null;
        clip.Notes.Add(new Note
        {
            Id = photo.Id,
            Text = photo.Caption,
            Image = photo.File,
            ImageWidth = photo.Width,
            CreatedAt = photo.CreatedAt,
        });
        RedirectNodeLinks(photo.Id, clip.Id);
        _dropTarget = null;
        Save();
        Rebuild();
        Toast(L.T($"夹到「{clip.Title}」了，现在共 {clip.Notes.Count} 张"));
    }

    /// <summary>从夹子里取下一页。图片页变回相片，钉在夹子右边（几张一起取下时错开）。</summary>
    private void DetachNote(Note note, Clip clip, int stagger = 0)
    {
        if (note.Image is { } file)
        {
            clip.Notes.Remove(note);
            // 钉在夹子右边；那里已经有相片时往右下错开，不完全叠住
            double x = Ui.Snap(Math.Max(0, clip.X) + ClipView.ViewWidth + 16 + stagger * 24);
            double y = Ui.Snap(Math.Max(0, clip.Y) + stagger * 24);
            while (Photos.Any(p => Math.Abs(p.X - x) < 4 && Math.Abs(p.Y - y) < 4)) { x += 24; y += 24; }
            Photos.Add(new Photo
            {
                Id = note.Id,
                File = file,
                Caption = note.Text,
                Width = note.ImageWidth ?? 260,
                CreatedAt = note.CreatedAt,
                X = x,
                Y = y,
            });
            return;
        }
        clip.Notes.Remove(note);
        note.X = -1;
        note.Y = -1;
        note.OrganizedAt = null;
        Data.Inbox.Add(note);
    }

    // ---------- 新建 ----------

    private void ShowNewClip()
    {
        var body = new StackPanel();
        body.Children.Add(Heading(L.T("新夹子")));
        body.Children.Add(Label(L.T("给它起个主题名，比如：联机 Bug")));
        var box = Ui.Input();
        box.AcceptsReturn = false;
        AutomationProperties.SetAutomationId(box, "ClipName");
        body.Children.Add(Ui.InputField(box));

        void Create()
        {
            string name = box.Text.Trim();
            if (name.Length == 0) name = L.T("未命名夹子");
            Data.Clips.Add(new Clip { Title = name, Color = Data.Clips.Count });
            Save();
            CloseOverlay();
            Rebuild();
            Toast(L.T("夹子钉好了，把便签拖上去吧"));
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Create(); e.Handled = true; }
        };
        body.Children.Add(ButtonRow(
            Ui.Btn(L.T("取消"), CloseOverlay, id: "ClipNameCancel"),
            Ui.Btn(L.T("钉到板上"), Create, Accent, "ClipNameOk")));
        ShowOverlay(body, 460, CloseOverlay);
        FocusWhenShown(box);
    }

    // ---------- 翻页查看 ----------

    private void ShowClipViewer(Clip clip, int startPage = 0)
    {
        int index = startPage;
        TextBox? editor = null;
        Action? commitEdit = null;
        // 下面的本地函数会用到这些控件，先声明，界面搭好时再赋值
        TextBox titleBox = null!;
        Button prev = null!, next = null!;
        TextBlock pageLabel = null!;
        StackPanel pageActions = null!;

        var root = new Grid { Width = 640 };
        root.Children.Add(new PixelFrame { Fill = Pixel.Brush(0x8F5F37), ShadowDepth = 4, Speckle = true });
        var content = new StackPanel { Margin = new Thickness(24, 18, 32, 26) };
        root.Children.Add(content);

        // 顶部：主题名（可直接改）和张数
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var close = Ui.Btn("×", () => CloseViewer(), Pixel.Brush(0xE08A74), "ClipClose");
        close.Width = 40;
        close.Padding = new Thickness(0, 5, 0, 7);
        close.Margin = new Thickness(12, 0, 0, 0);
        AutomationProperties.SetName(close, L.T("关闭"));
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        titleBox = Ui.Input(clip.Title);
        titleBox.AcceptsReturn = false;
        titleBox.FontSize = 24;
        titleBox.Foreground = WoodLight;
        titleBox.CaretBrush = WoodLight;
        titleBox.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(titleBox, "ClipTitle");
        AutomationProperties.SetName(titleBox, L.T("夹子主题名"));
        titleBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            CommitTitle();
            Keyboard.Focus(close);
            e.Handled = true;
        };
        titleBox.LostKeyboardFocus += (_, _) => CommitTitle();
        header.Children.Add(titleBox);
        content.Children.Add(header);

        // 中间：纸页。后面按剩余张数露出纸边
        var pageHost = new Grid { Height = 372, Background = Brushes.Transparent };
        var backLayers = new Grid();
        pageHost.Children.Add(backLayers);
        var page = new Grid { Margin = new Thickness(0, 12, 18, 18), RenderTransform = new TranslateTransform() };
        var pageFrame = new PixelFrame { ShadowDepth = 2, Speckle = true, DogEar = 8 };
        page.Children.Add(pageFrame);
        var pageBody = new DockPanel { Margin = new Thickness(22, 34, 28, 24) };
        page.Children.Add(pageBody);
        pageHost.Children.Add(page);
        var sprite = Ui.Sprite(Pixel.ClipSprite(clip.Color));
        sprite.HorizontalAlignment = HorizontalAlignment.Center;
        sprite.VerticalAlignment = VerticalAlignment.Top;
        sprite.Margin = new Thickness(0, -4, 18, 0);
        pageHost.Children.Add(sprite);
        content.Children.Add(pageHost);

        // 翻页
        var nav = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nav.ColumnDefinitions.Add(new ColumnDefinition());
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        prev = Ui.Btn(L.T("< 上一页"), () => Flip(-1), id: "ClipPrev");
        next = Ui.Btn(L.T("下一页 >"), () => Flip(1), id: "ClipNext");
        Grid.SetColumn(next, 2);
        pageLabel = Ui.Text("", WoodLight, wrap: false);
        pageLabel.HorizontalAlignment = HorizontalAlignment.Center;
        pageLabel.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(pageLabel, "ClipPage");
        Grid.SetColumn(pageLabel, 1);
        nav.Children.Add(prev);
        nav.Children.Add(pageLabel);
        nav.Children.Add(next);
        content.Children.Add(nav);

        // 操作
        var actions = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        pageActions = new StackPanel { Orientation = Orientation.Horizontal };
        var edit = Ui.Btn(L.T("编辑"), () => BeginEdit(), id: "ClipEdit");
        var takeOff = Ui.Btn(L.T("取下这张"), TakeOff, id: "ClipTakeOff");
        var removePage = Ui.Btn(L.T("删除这张"), DeletePage, id: "ClipDeletePage");
        takeOff.Margin = removePage.Margin = new Thickness(8, 0, 0, 0);
        pageActions.Children.Add(edit);
        pageActions.Children.Add(takeOff);
        pageActions.Children.Add(removePage);
        DockPanel.SetDock(pageActions, Dock.Left);
        actions.Children.Add(pageActions);
        var removeClip = Ui.Btn(L.T("拆掉夹子"), DeleteClip, Pixel.Brush(0xE08A74), "ClipDelete");
        DockPanel.SetDock(removeClip, Dock.Right);
        actions.Children.Add(removeClip);
        content.Children.Add(actions);

        pageHost.PreviewMouseWheel += (_, e) =>
        {
            // 这一页内容太长时，滚轮先滚内容
            if (pageBody.Children.OfType<ScrollViewer>().FirstOrDefault() is { ScrollableHeight: > 0 }) return;
            Flip(e.Delta < 0 ? 1 : -1);
            e.Handled = true;
        };

        Render();
        ShowRawOverlay(root, () =>
        {
            if (editor is not null) CancelEdit();
            else CloseViewer();
        }, key =>
        {
            if (Keyboard.FocusedElement is TextBox) return false;
            switch (key)
            {
                case Key.Left: case Key.Up: case Key.PageUp: Flip(-1); return true;
                case Key.Right: case Key.Down: case Key.PageDown: Flip(1); return true;
                default: return false;
            }
        });
        Keyboard.Focus(next);
        return;

        void Render()
        {
            editor = null;
            commitEdit = null;
            int total = clip.Notes.Count;
            index = total == 0 ? 0 : Math.Clamp(index, 0, total - 1);

            backLayers.Children.Clear();
            for (int i = Math.Min(2, total - index - 1); i >= 1; i--)
            {
                backLayers.Children.Add(new PixelFrame
                {
                    Fill = ClipView.PageFill(clip.Notes[index + i]),
                    ShadowDepth = 2,
                    Margin = new Thickness(i * 8, 12 + i * 8, 18 - i * 8, 18 - i * 8),
                });
            }

            pageBody.Children.Clear();
            if (total == 0)
            {
                pageFrame.Fill = Pixel.Paper;
                var empty = Ui.Text(L.T("这个夹子还是空的。\n回到板上，把便签或图片拖到夹子上就能夹住。"), Pixel.Muted);
                empty.VerticalAlignment = VerticalAlignment.Center;
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.TextAlignment = TextAlignment.Center;
                pageBody.Children.Add(empty);
            }
            else if (clip.Notes[index].Image is not null)
            {
                RenderPhotoPage(clip.Notes[index]);
            }
            else
            {
                var note = clip.Notes[index];
                pageFrame.Fill = ClipView.PageFill(note);
                var when = Ui.Text(L.Stamp(note.CreatedAt, year: true), Pixel.Muted, wrap: false);
                DockPanel.SetDock(when, Dock.Bottom);
                when.Margin = new Thickness(0, 8, 0, 0);
                pageBody.Children.Add(when);
                var text = Ui.Text(note.Text);
                AutomationProperties.SetAutomationId(text, "ClipPageText");
                text.MouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount == 2) { BeginEdit(); e.Handled = true; }
                };
                pageBody.Children.Add(new ScrollViewer
                {
                    Content = text,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Focusable = false,
                });
            }

            pageLabel.Text = total == 0 ? L.T("空") : L.T($"第 {index + 1} 页 / 共 {total} 页");
            prev.Opacity = index > 0 ? 1 : 0.5;
            next.Opacity = index < total - 1 ? 1 : 0.5;
            nav.Visibility = total == 0 ? Visibility.Hidden : Visibility.Visible;
            pageActions.Visibility = total == 0 ? Visibility.Hidden : Visibility.Visible;
        }

        // 图片页：图片尽量放大占满纸面，下面一行说明；双击图片看大图，双击说明改说明
        void RenderPhotoPage(Note note, bool editing = false)
        {
            pageFrame.Fill = ClipView.PageFill(note);
            var when = Ui.Text(L.Stamp(note.CreatedAt, year: true), Pixel.Muted, wrap: false);
            DockPanel.SetDock(when, Dock.Bottom);
            when.Margin = new Thickness(0, 6, 0, 0);
            pageBody.Children.Add(when);

            FrameworkElement caption;
            if (editing)
            {
                var box = Ui.Input(note.Text);
                box.AcceptsReturn = false;
                box.TextWrapping = TextWrapping.NoWrap;
                AutomationProperties.SetAutomationId(box, "ClipPageEditor");
                caption = box;
            }
            else
            {
                bool empty = note.Text.Length == 0;
                var text = Ui.Text(empty ? L.T("没有说明（双击这里写）") : note.Text, empty ? Pixel.Muted : Pixel.Ink, wrap: false);
                text.TextTrimming = TextTrimming.CharacterEllipsis;
                AutomationProperties.SetAutomationId(text, "ClipPageText");
                text.MouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount == 2) { BeginEdit(); e.Handled = true; }
                };
                caption = text;
            }
            caption.Margin = new Thickness(0, 8, 0, 0);
            DockPanel.SetDock(caption, Dock.Bottom);
            pageBody.Children.Add(caption);

            var path = PhotoStore.PathOf(_store.Dir, note.Image!);
            var source = PhotoStore.Load(path, 1200);
            if (source is null)
            {
                pageBody.Children.Add(Ui.Text(L.T("图片文件丢失了"), Pixel.Muted));
                return;
            }
            var image = new Image { Source = source, Stretch = Stretch.Uniform, Cursor = Cursors.Hand };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            AutomationProperties.SetAutomationId(image, "ClipPageImage");
            AutomationProperties.SetName(image, L.T("图片，双击看大图"));
            int at = index;
            image.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount != 2) return;
                e.Handled = true;
                commitEdit?.Invoke();
                ShowPhoto(new Photo { Id = note.Id, File = note.Image!, Caption = note.Text }, () => ShowClipViewer(clip, at), name =>
                {
                    // 夹子里的图片标记后，新图作为下一页插在原图后面
                    clip.Notes.Insert(Math.Min(at + 1, clip.Notes.Count), new Note { Text = note.Text, Image = name, ImageWidth = note.ImageWidth });
                    Save();
                    Rebuild();
                    ShowClipViewer(clip, at + 1);
                    Toast(L.T("标记好了，新图插在原图后面一页"));
                });
            };
            pageBody.Children.Add(new Border
            {
                Child = image,
                BorderBrush = Pixel.Brush(0xD8CFC0),
                BorderThickness = new Thickness(1),
                Background = Pixel.Brush(0xE9E2D4),
            });
        }

        void Flip(int direction)
        {
            commitEdit?.Invoke();
            int target = index + direction;
            if (target < 0 || target >= clip.Notes.Count) return;
            index = target;
            Render();

            // 分几步跳到位，而不是平滑滑动，保持像素游戏的手感
            var slide = new DoubleAnimationUsingKeyFrames();
            double[] steps = { 32, 16, 6, 0 };
            for (int i = 0; i < steps.Length; i++)
                slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(direction * steps[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 35))));
            ((TranslateTransform)page.RenderTransform).BeginAnimation(TranslateTransform.XProperty, slide);
        }

        void BeginEdit()
        {
            if (editor is not null || clip.Notes.Count == 0) return;
            var note = clip.Notes[index];
            pageBody.Children.Clear();
            bool photoPage = note.Image is not null;
            TextBox box;
            if (photoPage)
            {
                RenderPhotoPage(note, editing: true);
                box = pageBody.Children.OfType<TextBox>().First();
                box.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) { commitEdit?.Invoke(); Keyboard.Focus(next); e.Handled = true; }
                };
            }
            else
            {
                box = Ui.Input(note.Text, multiline: true);
                box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                AutomationProperties.SetAutomationId(box, "ClipPageEditor");
                pageBody.Children.Add(box);
            }
            editor = box;
            box.Focus();
            box.CaretIndex = box.Text.Length;

            commitEdit = () =>
            {
                string value = box.Text.Trim();
                // 图片页的说明可以清空；普通便签不能变成空白
                if ((value.Length > 0 || photoPage) && value != note.Text)
                {
                    note.Text = value;
                    note.OrganizedAt = null; // 内容变了，下次要重新整理
                    Save();
                }
                Render();
            };
            box.LostKeyboardFocus += (_, _) => { if (editor == box) commitEdit?.Invoke(); };
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    commitEdit?.Invoke();
                    Keyboard.Focus(next);
                    e.Handled = true;
                }
            };
        }

        void CancelEdit()
        {
            Render();
            Keyboard.Focus(next);
        }

        void CommitTitle()
        {
            string value = titleBox.Text.Trim();
            if (value.Length == 0) { titleBox.Text = clip.Title; return; }
            if (value == clip.Title) return;
            clip.Title = value;
            Save();
        }

        void CloseViewer()
        {
            commitEdit?.Invoke();
            CommitTitle();
            CloseOverlay();
            Rebuild();
        }

        void TakeOff()
        {
            commitEdit?.Invoke();
            if (clip.Notes.Count == 0) return;
            bool photo = clip.Notes[index].Image is not null;
            DetachNote(clip.Notes[index], clip);
            Save();
            Rebuild();
            Render();
            Keyboard.Focus(next);
            Toast(photo ? L.T("图片钉回板上了，在夹子右边") : L.T("这张放回板上了"));
        }

        void DeletePage()
        {
            commitEdit?.Invoke();
            if (clip.Notes.Count == 0) return;
            var note = clip.Notes[index];
            int at = index;
            string what = note.Image is null ? Shorten(note.Text, 60) : note.Text.Length > 0 ? L.T($"图片：{Shorten(note.Text, 50)}") : L.T("一张图片");
            ShowConfirm(note.Image is null ? L.T("删除这张便签？") : L.T("删除这张图片？"), what, L.T("删除"), () =>
            {
                clip.Notes.Remove(note);
                Save();
                Rebuild();
                ShowClipViewer(clip, at);
            }, () => ShowClipViewer(clip, at));
        }

        void DeleteClip()
        {
            commitEdit?.Invoke();
            CommitTitle();
            int at = index;
            string message = clip.Notes.Count == 0
                ? L.T("这个夹子是空的。")
                : L.T($"里面的 {clip.Notes.Count} 张不会删除，都会放回板上。");
            ShowConfirm(L.T($"拆掉夹子「{clip.Title}」？"), message, L.T("拆掉"), () =>
            {
                int photos = 0;
                foreach (var note in clip.Notes.ToList()) DetachNote(note, clip, note.Image is null ? 0 : photos++);
                Data.Clips.Remove(clip);
                Save();
                Rebuild();
                Toast(L.T("夹子拆掉了"));
            }, () => ShowClipViewer(clip, at));
        }
    }
}
