using System.Windows.Input;

namespace CorkBoard;

/// <summary>快捷键的显示文字、合法性判断和真实按键解析。</summary>
public static class Hotkeys
{
    public const ModifierKeys DefaultMods = ModifierKeys.Control | ModifierKeys.Alt;
    public const Key DefaultKey = Key.N;

    /// <summary>Alt 组合键和中文输入法开启时，e.Key 不是真正按下的键，要从别的属性取。</summary>
    public static Key RealKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    };

    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    /// <summary>必须带 Ctrl、Alt 或 Win，否则打字时会误触；F1-F24 可以单独用。</summary>
    public static bool IsValid(ModifierKeys mods, Key key)
    {
        if (key is Key.None || IsModifierKey(key)) return false;
        if (key is >= Key.F1 and <= Key.F24) return true;
        return (mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0;
    }

    /// <summary>放进句子里的快捷键：加上不可见的连字符，换行时不会把 Ctrl 和 +Enter 拆开。</summary>
    public static string Inline(string label) => label.Replace("+", "\u2060+\u2060");

    public static string Label(ModifierKeys mods, Key key)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(KeyName(key));
        return string.Join("+", parts);
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num" + (key - Key.NumPad0),
        Key.OemPlus => "=",
        Key.OemMinus => "-",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemTilde => "`",
        Key.OemQuestion => "/",
        Key.OemSemicolon => ";",
        Key.OemQuotes => "'",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.OemPipe => "\\",
        Key.Return => "Enter",
        Key.Prior => "PageUp",
        Key.Next => "PageDown",
        _ => key.ToString(),
    };
}
