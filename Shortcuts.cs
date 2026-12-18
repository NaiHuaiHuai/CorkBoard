using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CorkBoard;

/// <summary>一个可以自定义的快捷键。Global 表示在任何软件里都能按（系统级热键）。</summary>
public sealed record ShortcutDef(string Id, string Name, bool Global, ModifierKeys Mods, Key Key, string Note = "");

/// <summary>
/// 软件里所有能改的快捷键。改过的才写进 board.json 的 Shortcuts（没改过就不写，旧文件不变）；
/// “记便签”沿用原来的 HotkeyMods/HotkeyKey 两个字段。
/// </summary>
public static class Shortcuts
{
    public const string QuickNote = "quickNote";
    public const string Capture = "capture";
    public const string Search = "search";
    public const string PasteImage = "pasteImage";
    public const string NewNote = "newNote";
    public const string NextBoard = "nextBoard";
    public const string PrevBoard = "prevBoard";
    public const string Drawer = "drawer";
    public const string Tape = "tape";
    public const string Undo = "undo";
    public const string QuickSave = "quickSave";

    public static readonly ShortcutDef[] All =
    {
        new(QuickNote, L.T("记便签"), true, Hotkeys.DefaultMods, Hotkeys.DefaultKey, L.T("在任何软件里都能按")),
        new(Capture, L.T("截图贴到板上"), true, ModifierKeys.Control | ModifierKeys.Alt, Key.P, L.T("在任何软件里都能按")),
        new(QuickSave, L.T("便签里贴上"), false, ModifierKeys.Control, Key.Enter, L.T("在速记便签里按")),
        new(Search, L.T("搜索"), false, ModifierKeys.Control, Key.F),
        new(PasteImage, L.T("粘贴图片"), false, ModifierKeys.Control, Key.V, L.T("正在打字时照常粘贴文字")),
        new(NewNote, L.T("新便签"), false, ModifierKeys.Control, Key.N),
        new(Drawer, L.T("打开抽屉"), false, ModifierKeys.Control, Key.D),
        new(Tape, L.T("贴胶带"), false, ModifierKeys.Control, Key.T),
        new(Undo, L.T("撤销刚才的删除"), false, ModifierKeys.Control, Key.Z, L.T("提示条上有「撤销」时可用")),
        new(NextBoard, L.T("下一块木板"), false, ModifierKeys.Control, Key.Tab),
        new(PrevBoard, L.T("上一块木板"), false, ModifierKeys.Control | ModifierKeys.Shift, Key.Tab),
    };

    /// <summary>设置的来源（原来那块板的数据），启动时设好。</summary>
    public static BoardData Source { get; set; } = new();

    public static ShortcutDef Def(string id) => All.First(d => d.Id == id);

    public static (ModifierKeys Mods, Key Key) Get(string id)
    {
        if (id == QuickNote) return (Source.HotkeyMods, Source.HotkeyKey);
        if (Source.Shortcuts?.TryGetValue(id, out string? text) == true && Parse(text) is { } custom) return custom;
        var def = Def(id);
        return (def.Mods, def.Key);
    }

    public static string Label(string id)
    {
        var (mods, key) = Get(id);
        return Hotkeys.Label(mods, key);
    }

    /// <summary>保存新的组合键。等于默认值时从文件里删掉这一项。</summary>
    public static void Set(string id, ModifierKeys mods, Key key)
    {
        if (id == QuickNote)
        {
            Source.HotkeyMods = mods;
            Source.HotkeyKey = key;
            return;
        }
        var def = Def(id);
        if (def.Mods == mods && def.Key == key)
        {
            Source.Shortcuts?.Remove(id);
            if (Source.Shortcuts is { Count: 0 }) Source.Shortcuts = null;
            return;
        }
        Source.Shortcuts ??= new Dictionary<string, string>();
        Source.Shortcuts[id] = $"{(int)mods}+{key}";
    }

    private static (ModifierKeys, Key)? Parse(string text)
    {
        int plus = text.IndexOf('+');
        if (plus <= 0) return null;
        if (!int.TryParse(text[..plus], out int mods)) return null;
        if (!Enum.TryParse(text[(plus + 1)..], out Key key)) return null;
        return ((ModifierKeys)mods, key);
    }

    /// <summary>已经被别的功能用了的话，返回那个功能。</summary>
    public static ShortcutDef? Conflict(string id, ModifierKeys mods, Key key) =>
        All.FirstOrDefault(d => d.Id != id && Get(d.Id) == (mods, key));

    /// <summary>这次按键是不是某个软件内快捷键。</summary>
    public static bool Matches(string id, KeyEventArgs e)
    {
        var (mods, key) = Get(id);
        return Hotkeys.RealKey(e) == key && Keyboard.Modifiers == mods;
    }

    /// <summary>正在打字时，和文字编辑冲突的快捷键（粘贴、撤销）交给输入框自己处理。</summary>
    public static bool TypingInTextBox => Keyboard.FocusedElement is TextBoxBase;
}
