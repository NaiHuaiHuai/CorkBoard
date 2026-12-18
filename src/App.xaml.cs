using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CorkBoard;

public partial class App : Application
{
    private Mutex? _mutex;
    private EventWaitHandle? _showSignal;
    private Store _store = null!;
    private MainWindow _main = null!;
    private QuickNoteWindow _quick = null!;
    private Forms.NotifyIcon? _tray;
    private HwndSource? _hotkeySource;
    private IntPtr _trayIconHandle;

    private Forms.ToolStripItem? _trayNewNote;
    private Forms.ToolStripItem? _trayCapture;

    public bool HotkeyOk { get; private set; }
    public string HotkeyLabel => Shortcuts.Label(Shortcuts.QuickNote);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 测试时可以指定独立的数据目录，互不影响
        string suffix = Environment.GetEnvironmentVariable("CORKBOARD_DATA") is { Length: > 0 } ? "-test" : "";
        _mutex = new Mutex(true, "CorkBoard.SingleInstance" + suffix, out bool first);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "CorkBoard.Show" + suffix);
        if (!first)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }

        new Thread(() =>
        {
            while (_showSignal.WaitOne())
                Dispatcher.BeginInvoke(ShowMain);
        }) { IsBackground = true }.Start();

        _store = new Store();
        if (_store.Main.Language is null)
        {
            // 第一次打开（或从旧版升级）：先选语言，再建主窗口和新手教程
            var page = new LanguageWindow(L.SystemDefault);
            page.ShowDialog();
            _store.SetLanguage(page.Choice);
        }
        Shortcuts.Source = _store.Main;
        Backups.Start(_store);
        _main = new MainWindow(_store, ShowQuickNote);
        _quick = new QuickNoteWindow(AddNote, () => _main.ImportClipboardImage(), files => _main.ImportImageFile(files));

        CreateTray();
        RegisterGlobalHotkey();

        _main.Show();
        if (_store.LoadWarning is { } warning) _main.Toast(warning);
        var busy = Shortcuts.All.Where(d => d.Global && !IsActive(d.Id)).Select(d => L.T($"{d.Name}（{Shortcuts.Label(d.Id)}）")).ToList();
        if (busy.Count > 0) _main.Toast(L.T($"快捷键 {L.Join(busy)} 被其他软件占用了，可以在设置里换一个"));
    }

    private void AddNote(string text, int color, string? image)
    {
        if (image is not null)
        {
            _main.AddQuickPhoto(image, text.ReplaceLineEndings(" "));
            return;
        }
        _store.Data.Inbox.Add(new Note { Text = text, Color = color });
        _store.Save();
        _main.Rebuild();
        _main.Toast(_store.Index.Boards.Count > 1 ? L.T($"贴到「{_store.Current.Name}」了") : L.T("贴上了"));
    }

    private CaptureWindow? _capture;

    /// <summary>截图热键：定格屏幕、框选，钉到当前木板。</summary>
    public void StartCapture()
    {
        if (_capture is not null) return;
        var (shot, bounds) = CaptureWindow.GrabScreen();
        _capture = new CaptureWindow(shot, bounds, _store.Current.Name, (crop, caption) => _main.AddCapturedPhoto(crop, caption));
        _capture.Closed += (_, _) => _capture = null;
        _capture.Show();
        _capture.Activate();
    }

    public void ShowQuickNote()
    {
        _quick.SetTarget(_store.Index.Boards.Count > 1 ? _store.Current.Name : null);
        _quick.Open();
    }

    private void ShowMain()
    {
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    private bool _restart;

    /// <summary>恢复备份后重新打开：不再保存任何东西，退出后立刻启动一个新的自己。</summary>
    public void Restart()
    {
        _store.Frozen = true;
        _restart = true;
        _main.AllowClose();
        Shutdown();
    }

    private void ExitApp()
    {
        _store.Save();
        _main.AllowClose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_hotkeySource is not null)
        {
            foreach (int hotkey in GlobalIds.Values) UnregisterHotKey(_hotkeySource.Handle, hotkey);
            _hotkeySource.Dispose();
            _hotkeySource = null;
        }
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        if (_trayIconHandle != IntPtr.Zero) DestroyIcon(_trayIconHandle);
        if (_restart && Environment.ProcessPath is { } exe)
        {
            // 先放开单实例锁，新进程才不会以为已经有一个在运行
            _mutex?.ReleaseMutex();
            _mutex?.Dispose();
            _mutex = null;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
        }
        base.OnExit(e);
    }

    // ---------- 托盘 ----------

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        _trayNewNote = menu.Items.Add("", null, (_, _) => Dispatcher.BeginInvoke(ShowQuickNote));
        _trayCapture = menu.Items.Add("", null, (_, _) => Dispatcher.BeginInvoke(StartCapture));
        menu.Items.Add(L.T("打开软木板"), null, (_, _) => Dispatcher.BeginInvoke(ShowMain));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.T("退出"), null, (_, _) => Dispatcher.BeginInvoke(ExitApp));

        _tray = new Forms.NotifyIcon
        {
            Icon = MakeIcon(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        UpdateTrayText();
        _tray.MouseClick += (_, ev) =>
        {
            if (ev.Button == Forms.MouseButtons.Left) Dispatcher.BeginInvoke(ShowMain);
        };
    }

    private void UpdateTrayText()
    {
        if (_tray is not null) _tray.Text = L.T($"软木板 · {HotkeyLabel} 记便签");
        if (_trayNewNote is not null) _trayNewNote.Text = L.T($"新便签\t{HotkeyLabel}");
        if (_trayCapture is not null) _trayCapture.Text = L.T($"截图贴到板上\t{Shortcuts.Label(Shortcuts.Capture)}");
    }

    private Drawing.Icon MakeIcon()
    {
        const int scale = 2;
        var rows = Pixel.AppIconRows;
        using var bmp = new Drawing.Bitmap(rows[0].Length * scale, rows.Length * scale);
        var source = Pixel.AppIcon;
        var px = new uint[source.PixelWidth * source.PixelHeight];
        source.CopyPixels(px, source.PixelWidth * 4, 0);
        for (int y = 0; y < bmp.Height; y++)
        for (int x = 0; x < bmp.Width; x++)
            bmp.SetPixel(x, y, Drawing.Color.FromArgb((int)px[y / scale * source.PixelWidth + x / scale]));
        _trayIconHandle = bmp.GetHicon();
        return Drawing.Icon.FromHandle(_trayIconHandle);
    }

    // ---------- 全局快捷键 ----------

    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000; // ModifierKeys 的数值和系统的 MOD_* 一致，可以直接传

    /// <summary>系统级快捷键：功能 → 注册用的编号。</summary>
    private static readonly Dictionary<string, int> GlobalIds = new()
    {
        [Shortcuts.QuickNote] = 0x4342,
        [Shortcuts.Capture] = 0x4343,
    };
    private readonly HashSet<string> _globalOk = new();

    private void RegisterGlobalHotkey()
    {
        _hotkeySource = new HwndSource(new HwndSourceParameters("CorkBoardHotkey") { Width = 0, Height = 0, WindowStyle = 0 });
        _hotkeySource.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool handled) =>
        {
            if (msg != WmHotkey) return IntPtr.Zero;
            int id = wParam.ToInt32();
            if (id == GlobalIds[Shortcuts.QuickNote]) { ShowQuickNote(); handled = true; }
            else if (id == GlobalIds[Shortcuts.Capture]) { StartCapture(); handled = true; }
            return IntPtr.Zero;
        });
        ResumeHotkey();
    }

    private bool Register(string id, ModifierKeys mods, Key key) => RegisterHotKey(
        _hotkeySource!.Handle, GlobalIds[id], (uint)mods | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key));

    /// <summary>这个系统级快捷键现在是否生效（没被别的软件占用）。软件内快捷键总是 true。</summary>
    public bool IsActive(string id) => !GlobalIds.ContainsKey(id) || _globalOk.Contains(id);

    /// <summary>录制新快捷键时先全部注销，否则按下同样的组合会直接触发，录不到。</summary>
    public void SuspendHotkey()
    {
        foreach (int hotkey in GlobalIds.Values) UnregisterHotKey(_hotkeySource!.Handle, hotkey);
        _globalOk.Clear();
        HotkeyOk = false;
    }

    public void ResumeHotkey()
    {
        _globalOk.Clear();
        foreach (var (id, hotkey) in GlobalIds)
        {
            UnregisterHotKey(_hotkeySource!.Handle, hotkey);
            var (mods, key) = Shortcuts.Get(id);
            if (Register(id, mods, key)) _globalOk.Add(id);
        }
        HotkeyOk = _globalOk.Contains(Shortcuts.QuickNote);
    }

    /// <summary>
    /// 换一个快捷键。和别的功能重复时返回那个功能的名字；系统级的被其他软件占用时返回 "busy"；成功返回 null。
    /// 失败时保持原来的不变。
    /// </summary>
    public string? TryChangeShortcut(string id, ModifierKeys mods, Key key)
    {
        if (Shortcuts.Conflict(id, mods, key) is { } other) return other.Name;
        if (GlobalIds.TryGetValue(id, out int hotkey))
        {
            UnregisterHotKey(_hotkeySource!.Handle, hotkey);
            if (!Register(id, mods, key))
            {
                ResumeHotkey();
                return "busy";
            }
        }
        Shortcuts.Set(id, mods, key);
        _store.Save();
        ResumeHotkey();
        UpdateTrayText();
        return null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
