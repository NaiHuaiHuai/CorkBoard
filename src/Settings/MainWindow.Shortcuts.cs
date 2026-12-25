using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CorkBoard;

/// <summary>软件内快捷键的分发，以及设置里的“快捷键”页。</summary>
public partial class MainWindow
{
    /// <summary>板面上（没有打开面板时）按下的键。是某个快捷键就执行并返回 true。</summary>
    private bool HandleShortcut(KeyEventArgs e)
    {
        if (Shortcuts.Matches(Shortcuts.NextBoard, e)) { SwitchRelative(1); return true; }
        if (Shortcuts.Matches(Shortcuts.PrevBoard, e)) { SwitchRelative(-1); return true; }
        if (Shortcuts.Matches(Shortcuts.Search, e)) { ShowSearch(); return true; }
        if (Shortcuts.Matches(Shortcuts.NewNote, e)) { _newNote(); return true; }
        if (Shortcuts.Matches(Shortcuts.Drawer, e)) { ToggleDrawer(); return true; }
        if (Shortcuts.Matches(Shortcuts.Tape, e))
        {
            if (_pulling) CancelPull(L.T("胶带缩回去了"));
            else StartTapeMode(Mouse.GetPosition(TapeLayer));
            return true;
        }
        // 正在打字时，粘贴、撤销和缩放快捷键交给输入框/系统处理
        if (Shortcuts.TypingInTextBox) return false;
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (Hotkeys.RealKey(e))
            {
                case Key.D0:
                case Key.NumPad0:
                    ResetCamera();
                    return true;
                case Key.OemPlus:
                case Key.Add:
                    ZoomAroundCenter(_zoom * 1.2);
                    return true;
                case Key.OemMinus:
                case Key.Subtract:
                    ZoomAroundCenter(_zoom / 1.2);
                    return true;
            }
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && Hotkeys.RealKey(e) is Key.D0 or Key.NumPad0)
        {
            FitAllNodes();
            return true;
        }
        if (Shortcuts.Matches(Shortcuts.PasteImage, e)) return PasteImage(null);
        if (Shortcuts.Matches(Shortcuts.Undo, e) && _toastUndo is { } undo)
        {
            undo();
            return true;
        }
        return false;
    }

    /// <summary>中文输入法（微软拼音等）自己占用的组合键：软件可能根本收不到。</summary>
    private static string? ImeWarning(ModifierKeys mods, Key key) => (mods, key) switch
    {
        (ModifierKeys.Control | ModifierKeys.Shift, Key.F) => L.T("简繁切换"),
        (ModifierKeys.Control, Key.Space) => L.T("中英文切换"),
        (ModifierKeys.Control, Key.OemPeriod) => L.T("中英文标点切换"),
        (ModifierKeys.Control | ModifierKeys.Shift, Key.B) => L.T("全半角切换"),
        _ => null,
    };

    // ---------- 设置：快捷键 ----------

    private void ShowShortcutSettings(Action back)
    {
        var app = (App)Application.Current;
        var body = new StackPanel();
        body.Children.Add(Heading(L.T("快捷键")));
        body.Children.Add(Ui.Text(L.T("点一下右边的按键，再按下新的组合键。要带 Ctrl、Alt 或 Win（F1-F24 可以单独用）。Esc 固定用来取消和关闭。改完按了没反应的话，可能被输入法或其他软件占用了，换一个试试。"), Pixel.Muted));

        var status = Ui.Text("", Pixel.Muted);
        status.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetAutomationId(status, "ShortcutStatus");

        var list = new StackPanel { Margin = new Thickness(0, 12, 8, 0) };
        var buttons = new Dictionary<string, Button>();
        string? capturing = null;

        void ShowAll()
        {
            foreach (var (id, button) in buttons)
            {
                button.Content = Shortcuts.Label(id);
                button.Foreground = app.IsActive(id) ? Pixel.Ink : Pixel.Red;
            }
        }
        void Stop()
        {
            if (capturing is null) return;
            capturing = null;
            _capturingHotkey = false;
            app.ResumeHotkey();
            ShowAll();
        }
        void Apply(string id, ModifierKeys mods, Key key)
        {
            var def = Shortcuts.Def(id);
            string label = Hotkeys.Label(mods, key);
            capturing = null;
            _capturingHotkey = false;
            string? problem = app.TryChangeShortcut(id, mods, key);
            ShowAll();
            status.Foreground = problem is null ? Pixel.Green : Pixel.Red;
            status.Text = problem switch
            {
                null when ImeWarning(mods, key) is { } ime => L.T($"改好了，不过中文输入法常用 {label} 做「{ime}」，可能会被输入法拦下、按了没反应。"),
                null => L.T($"改好了：{def.Name} 现在是 {label}。"),
                "busy" => L.T($"{label} 被其他软件占用了，{def.Name} 继续用 {Shortcuts.Label(id)}。"),
                _ => L.T($"{label} 已经给「{problem}」用了，先把那个换掉再来。"),
            };
            UpdateChrome();
        }

        foreach (var def in Shortcuts.All)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            title.Children.Add(Ui.Text(def.Name, wrap: false));
            if (def.Global)
            {
                var chip = Ui.Chip(L.T("全局"), Pixel.Brush(0x3D8FC4));
                chip.Margin = new Thickness(8, 0, 0, 0);
                title.Children.Add(chip);
            }
            name.Children.Add(title);
            if (def.Note.Length > 0) name.Children.Add(Ui.Text(def.Note, Pixel.Muted));
            row.Children.Add(name);

            var capture = Ui.Btn("", () => { }, id: "Key_" + def.Id);
            capture.MinWidth = 190;
            AutomationProperties.SetName(capture, def.Name);
            Grid.SetColumn(capture, 1);
            row.Children.Add(capture);
            buttons[def.Id] = capture;

            var reset = Ui.Btn(L.T("默认"), () =>
            {
                Stop();
                Apply(def.Id, def.Mods, def.Key);
            }, id: "KeyReset_" + def.Id);
            reset.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(reset, 2);
            row.Children.Add(reset);

            capture.Click += (_, _) =>
            {
                Stop();
                capturing = def.Id;
                _capturingHotkey = true;
                app.SuspendHotkey();
                capture.Content = L.T("请按下组合键…");
                status.Foreground = Pixel.Muted;
                status.Text = L.T($"正在改「{def.Name}」。按 Esc 取消。");
                Keyboard.Focus(capture);
            };
            capture.PreviewKeyDown += (_, e) =>
            {
                if (capturing != def.Id) return;
                e.Handled = true;
                Key key = Hotkeys.RealKey(e);
                if (Hotkeys.IsModifierKey(key)) return;
                if (key == Key.Escape)
                {
                    Stop();
                    status.Text = "";
                    return;
                }
                ModifierKeys mods = Keyboard.Modifiers;
                if (!Hotkeys.IsValid(mods, key))
                {
                    status.Foreground = Pixel.Red;
                    status.Text = L.T($"{Hotkeys.Label(mods, key)} 打字时容易误触。要带 Ctrl、Alt 或 Win（F1-F24 可以单独用）。");
                    return;
                }
                Apply(def.Id, mods, key);
            };
            capture.LostKeyboardFocus += (_, _) =>
            {
                if (capturing == def.Id) Stop();
            };
            list.Children.Add(row);
        }

        body.Children.Add(new ScrollViewer
        {
            Content = list,
            MaxHeight = Math.Max(240, ActualHeight - 330),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        });
        body.Children.Add(status);

        void Close()
        {
            Stop();
            back();
        }
        var resetAll = Ui.Btn(L.T("全部恢复默认"), () =>
        {
            Stop();
            // 先把所有改过的清掉再逐个设回，避免中途互相“重复”
            Shortcuts.Source.Shortcuts = null;
            foreach (var def in Shortcuts.All) app.TryChangeShortcut(def.Id, def.Mods, def.Key);
            ShowAll();
            status.Foreground = Pixel.Green;
            status.Text = L.T("都恢复成默认了。");
            UpdateChrome();
        }, id: "KeyResetAll");
        body.Children.Add(ButtonRow(resetAll, Ui.Btn(L.T("返回"), Close, id: "ShortcutsBack")));
        ShowAll();
        ShowOverlay(body, 640, Close);
    }
}
