using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CorkBoard;

public partial class MainWindow : Window
{
    private readonly Store _store;
    private readonly Action _newNote;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private Action? _toastUndo;
    private int _z = 1;
    private bool _exiting;

    private BoardData Data => _store.Data;

    /// <summary>全局设置（AI、快捷键、整理规则）都存在原来那块板的文件里。</summary>
    private BoardData Settings => _store.Main;

    public MainWindow(Store store, Action newNote)
    {
        _store = store;
        _newNote = newNote;
        InitializeComponent();

        LogoImage.Source = Pixel.AppIcon;
        TopRail.Background = Pixel.TileBrush(Pixel.Wood(false));
        Frame.Background = Pixel.TileBrush(Pixel.Wood(false));
        Overlay.Background = Pixel.TileBrush(Pixel.Dither());
        ApplyMaterial();

        NewNoteButton.Click += (_, _) => _newNote();
        NewClipButton.Click += (_, _) => ShowNewClip();
        BoardButton.Click += (_, _) => ShowBoardRack();
        InitViewport();
        InitLinks();
        InitTape();
        InitPhotos();
        InitDrawer();
        InitTutorial();
        OrganizeButton.Click += (_, _) => StartOrganize();
        UndoButton.Click += (_, _) => ConfirmUndo();
        TidyButton.Click += (_, _) => Tidy();
        SettingsButton.Click += (_, _) => ShowSettings();
        MaterialButton.Click += (_, _) =>
        {
            Data.Material = (Data.Material + 1) % Pixel.MaterialNames.Length;
            ApplyMaterial();
            Save();
        };
        MinButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaxButton.Click += (_, _) => ToggleMaximize();
        CloseButton.Click += (_, _) => Hide();

        TopRail.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) ToggleMaximize();
            else DragMove();
        };
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        Closing += (_, e) =>
        {
            if (_exiting) return;
            e.Cancel = true;
            Hide();
        };

        Loaded += (_, _) =>
        {
            LoadCameraForCurrentBoard();
            Rebuild();
        };
#if DEBUG
        HookTestOpen();
#endif
        PreviewKeyDown += (_, e) =>
        {
            // 录制快捷键时，所有按键都交给录制按钮
            if (_capturingHotkey) return;
            // 新手教程打开时，按键只给教程用
            if (_tutorialOpen) { TutorialKey(e); return; }
            if (Overlay.Visibility != Visibility.Visible)
            {
                if (HandleShortcut(e)) e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape && _escapeOverlay is not null)
            {
                _escapeOverlay();
                e.Handled = true;
            }
            else if (_overlayKey?.Invoke(e.Key) == true)
            {
                e.Handled = true;
            }
        };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBox.Visibility = Visibility.Collapsed;
            _toastUndo = null;
        };
        ToastUndo.Click += (_, _) => _toastUndo?.Invoke();
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void ApplyMaterial()
    {
        int index = Math.Clamp(Data.Material, 0, Pixel.MaterialNames.Length - 1);
        UpdateBackdropBrush(index);
        MaterialButton.Content = Pixel.MaterialNames[index];
    }

    public void Save() => _store.Save();

    public void Toast(string message) => Toast(message, null);

    /// <summary>有 undo 时显示“撤销”按钮，并多停留一会儿。</summary>
    private void Toast(string message, Action? undo)
    {
        ToastText.Text = message;
        _toastUndo = undo;
        ToastUndo.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;
        ToastBox.IsHitTestVisible = undo is not null;
        ToastBox.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(undo is null ? 3 : 6);
        _toastTimer.Start();
    }

    // ---------- 板面 ----------

    public void Rebuild()
    {
        _dropTarget = null;
        BoardCanvas.Children.Clear();
        foreach (var clip in Data.Clips) AddClip(clip);
        foreach (var note in Data.Inbox) AddNote(note);
        foreach (var photo in Data.Photos ?? new()) AddPhoto(photo);
        foreach (var sheet in Data.Sheets) AddSheet(sheet);
        BoardCanvas.UpdateLayout();
        PlaceNew(all: false);
        BuildTapes();
        BuildLinks();
        RefreshDrawer();
        UpdateChrome();
    }

    private void Place(FrameworkElement view, double x, double y)
    {
        Canvas.SetLeft(view, BoardPlacement.IsUnplaced(x, y) ? 0 : x);
        Canvas.SetTop(view, BoardPlacement.IsUnplaced(x, y) ? 0 : y);
        BoardCanvas.Children.Add(view);
    }

    private void SaveMoved()
    {
        Save();
        PositionLinks();
    }

    private void AddNote(Note note)
    {
        var view = new NoteView(note, this);
        Place(view, note.X, note.Y);
        BindNodeLinks(view, view);
        Ui.MakeDraggable(view, view, BoardCanvas,
            done: (x, y, p) =>
            {
                HighlightDrop(null);
                view.Opacity = 1;
                if (ClipAt(p) is { } target)
                {
                    AttachNote(note, target.Model);
                    return;
                }
                (note.X, note.Y) = BoardPlacement.SafeCoords(x, y);
                SaveMoved();
            },
            moved: p =>
            {
                // 便签比夹子大，会把它盖住：悬在夹子上时变半透明，才看得到夹子抬起来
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

    private void AddClip(Clip clip)
    {
        var view = new ClipView(clip, file => PhotoStore.PathOf(_store.Dir, file));
        Place(view, clip.X, clip.Y);
        BindNodeLinks(view, view);
        view.MouseLeftButtonDown += (_, _) => BringToFront(view);
        Ui.MakeDraggable(view, view, BoardCanvas,
            done: (x, y, _) =>
            {
                (clip.X, clip.Y) = BoardPlacement.SafeCoords(x, y);
                SaveMoved();
            },
            moved: _ => PositionLinks(),
            cancelled: PositionLinks,
            clicked: () => ShowClipViewer(clip));
    }

    public void BringToFront(FrameworkElement view) => Panel.SetZIndex(view, ++_z);

    private void UpdateChrome()
    {
        int count = Data.Inbox.Count;
        OrganizeButton.Content = count > 0 ? L.T($"交给 {AiName} ({count})") : L.T($"交给 {AiName}");
        OrganizeButton.IsEnabled = count > 0 || Data.Clips.Any(c => c.SendableNotes().Count > 0);
        UndoButton.IsEnabled = Data.History.Count > 0;
        EmptyHint.Visibility = count == 0 && Data.Sheets.Count == 0 && Data.Clips.Count == 0 && (Data.Photos?.Count ?? 0) == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHintLine.Text = L.T($"按 {Hotkeys.Inline(((App)Application.Current).HotkeyLabel)} 随时贴一张便签，写完按 {Hotkeys.Inline(Shortcuts.Label(Shortcuts.QuickSave))}");
        BoardName.Text = _store.Current.Name;
        Title = _store.Index.Boards.Count > 1 ? L.T($"软木板 · {_store.Current.Name}") : L.T("软木板");
    }

    private void UpdateCanvasSize() { }

    private const double Gutter = 24;
    private const double NoteGap = 16;
    private const double SheetsLeft = Gutter + 2 * (NoteView.ViewWidth + NoteGap) + 12;
    private const double SheetStep = SheetView.ViewWidth + 20;

    /// <summary>左边两列先放夹子、再放待整理的便签，右边按瀑布流放清单。</summary>
    private void PlaceNew(bool all)
    {
        var clips = BoardCanvas.Children.OfType<ClipView>().ToList();
        var notes = BoardCanvas.Children.OfType<NoteView>().ToList();
        var placed = new List<FrameworkElement>();
        placed.AddRange(clips.Where(v => !all && !BoardPlacement.IsUnplaced(v.Model.X, v.Model.Y)));
        placed.AddRange(notes.Where(v => !all && !BoardPlacement.IsUnplaced(v.Note.X, v.Note.Y)));

        foreach (var view in clips.Where(v => all || BoardPlacement.IsUnplaced(v.Model.X, v.Model.Y)))
        {
            var (x, y) = FreeNoteSlot(view, placed);
            view.Model.X = x;
            view.Model.Y = y;
            Canvas.SetLeft(view, x);
            Canvas.SetTop(view, y);
            placed.Add(view);
        }
        foreach (var view in notes.Where(v => all || BoardPlacement.IsUnplaced(v.Note.X, v.Note.Y)))
        {
            var (x, y) = FreeNoteSlot(view, placed);
            view.Note.X = x;
            view.Note.Y = y;
            Canvas.SetLeft(view, x);
            Canvas.SetTop(view, y);
            placed.Add(view);
        }

        var sheets = BoardCanvas.Children.OfType<SheetView>().ToList();
        double available = Math.Max(BoardViewport.ActualWidth, ActualWidth - 60) - SheetsLeft - Gutter;
        int columns = Math.Max(1, (int)(available / SheetStep));
        var bottoms = new double[columns];
        Array.Fill(bottoms, Gutter);

        // 用胶带粘在一起的清单当作一整块来排，保持彼此的相对位置
        var groups = SheetGroups(sheets);
        var fixedGroups = groups.Where(g => !all && g.All(v => !BoardPlacement.IsUnplaced(v.Sheet.X, v.Sheet.Y))).ToList();
        foreach (var view in fixedGroups.SelectMany(g => g))
        {
            int col = Math.Clamp((int)((view.Sheet.X - SheetsLeft + SheetStep / 2) / SheetStep), 0, columns - 1);
            bottoms[col] = Math.Max(bottoms[col], view.Sheet.Y + HeightOf(view) + NoteGap);
        }
        foreach (var group in groups.Except(fixedGroups))
        {
            double left = group.Min(v => Canvas.GetLeft(v)), top = group.Min(v => Canvas.GetTop(v));
            double width = group.Max(v => Canvas.GetLeft(v) + v.Width) - left;
            double height = group.Max(v => Canvas.GetTop(v) + HeightOf(v)) - top;
            int span = Math.Clamp((int)Math.Ceiling((width - SheetView.ViewWidth) / SheetStep) + 1, 1, columns);

            int bestCol = 0;
            double bestTop = double.MaxValue;
            for (int c = 0; c + span <= columns; c++)
            {
                double y = bottoms.Skip(c).Take(span).Max();
                if (y < bestTop) { bestTop = y; bestCol = c; }
            }
            double dx = SheetsLeft + bestCol * SheetStep - left, dy = bestTop - top;
            foreach (var view in group)
            {
                view.Sheet.X = Canvas.GetLeft(view) + dx;
                view.Sheet.Y = Canvas.GetTop(view) + dy;
                Canvas.SetLeft(view, view.Sheet.X);
                Canvas.SetTop(view, view.Sheet.Y);
            }
            for (int c = bestCol; c < bestCol + span; c++) bottoms[c] = bestTop + height + NoteGap;
        }
        PositionTapes();
        PositionLinks();
        Save();
    }

    private static (double, double) FreeNoteSlot(FrameworkElement view, List<FrameworkElement> placed)
    {
        double height = HeightOf(view);
        for (double y = Gutter; ; y += 12)
        {
            for (int col = 0; col < 2; col++)
            {
                double x = Gutter + col * (NoteView.ViewWidth + NoteGap);
                var rect = new Rect(x, y, NoteView.ViewWidth, height + NoteGap);
                bool blocked = placed.Any(p => rect.IntersectsWith(new Rect(Canvas.GetLeft(p), Canvas.GetTop(p), NoteView.ViewWidth, HeightOf(p) + NoteGap)));
                if (!blocked) return (x, y);
            }
        }
    }

    /// <summary>窗口收在托盘时不会布局，ActualHeight 是 0，需要自己量一次。</summary>
    private static double HeightOf(FrameworkElement view)
    {
        if (view.ActualHeight > 0) return view.ActualHeight;
        view.Measure(new Size(view.Width, double.PositiveInfinity));
        return view.DesiredSize.Height;
    }

    private void Tidy()
    {
        PlaceNew(all: true);
        ResetCamera();
        Toast(L.T("摆整齐了"));
    }

    // ---------- 删除与撤销 ----------

    public void DeleteNote(Note note, FrameworkElement view)
    {
        int index = Data.Inbox.IndexOf(note);
        if (index < 0) return;
        var links = Links.Where(l => l.From == note.Id || l.To == note.Id).ToList();
        DropOff(view,
            () =>
            {
                Data.Inbox.Remove(note);
                foreach (var l in links) RemoveLink(l);
            },
            () =>
            {
                Data.Inbox.Insert(Math.Min(index, Data.Inbox.Count), note);
                RestoreLinks(links);
            },
            L.T("便签掉下去了"));
    }

    public void DeleteSheet(Sheet sheet, FrameworkElement view)
    {
        int index = Data.Sheets.IndexOf(sheet);
        if (index < 0) return;
        // 粘着它的胶带和图钉连线一起拿掉；撤销时再贴回去
        var tapes = Tapes.Where(t => t.A == sheet.Id || t.B == sheet.Id).ToList();
        var links = Links.Where(l => l.From == sheet.Id || l.To == sheet.Id).ToList();
        DropOff(view,
            () =>
            {
                Data.Sheets.Remove(sheet);
                foreach (var t in tapes) RemoveTape(t);
                foreach (var l in links) RemoveLink(l);
            },
            () =>
            {
                Data.Sheets.Insert(Math.Min(index, Data.Sheets.Count), sheet);
                foreach (var t in tapes) AddTape(t);
                RestoreLinks(links);
            },
            L.T($"清单「{Shorten(sheet.Title, 12)}」掉下去了"));
    }

    /// <summary>删除不再二次确认，所以提示条上留几秒“撤销”，防止手滑。</summary>
    private void DropOff(FrameworkElement view, Action remove, Action restore, string message)
    {
        // 动效要用原来的画面，得在移除之前截图
        var captured = DropEffect.Capture(view);

        remove();
        Save();
        Rebuild();
        if (captured is { } drop) DropEffect.Play(drop.Image, drop.Bounds);

        Toast(message, () =>
        {
            restore();
            Save();
            Rebuild();
            Toast(L.T("恢复了"));
        });
    }

    private void ConfirmUndo()
    {
        var last = Data.History.LastOrDefault();
        if (last is null) return;
        ShowConfirm(
            L.T("撤销最近一次整理？"),
            L.T($"{last.At:MM-dd HH:mm}  {last.Summary}\n会移除那次新增的 {last.AddedItemIds.Count} 条（含勾选状态），") +
            (last.OrganizedNoteIds.Count > 0
                ? L.T($"夹子里的 {last.OrganizedNoteIds.Count} 张便签恢复为未整理。")
                : L.T($"{last.ArchivedNoteIds.Count} 张便签回到板上。")) + L.T("其他内容不受影响。"),
            L.T("撤销"), () =>
            {
                Organizer.UndoLast(Data);
                Save();
                Rebuild();
                Toast(L.T("已撤销这次整理"));
            });
    }

    public static string Shorten(string text, int max)
    {
        string flat = text.ReplaceLineEndings(" ");
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    /// <summary>真正退出时调用，跳过“关窗=收到托盘”的逻辑。</summary>
    public void AllowClose()
    {
        FlushCameraSave();
        _exiting = true;
    }
}
