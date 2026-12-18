using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows.Markup;

namespace CorkBoard;

/// <summary>
/// 界面文字的多语言。代码里直接写中文：L.T("板子还是空的")、L.T($"共 {n} 张")。
/// 中文就是原文和兜底；英文从 Assets/lang/en.json 里按“中文模板”查，
/// 模板里的插值写成 {0} {1}…（按出现顺序编号），英文可以调换顺序、改日期格式、分单复数：
///   "共 {0} 张" → "{0} {0:note|notes}"      "收于 {0}" → "Put away {0:MMM d}"
/// 语言只在启动时设置一次，切换语言要重启软件。
/// </summary>
public static class L
{
    public const string Chinese = "zh-Hans";
    public const string English = "en";

    public static string Lang { get; private set; } = Chinese;
    public static bool IsEnglish => Lang == English;

    private static Dictionary<string, string>? _map;
    private static readonly HashSet<string> _missing = new();
    private static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en-US");

    /// <summary>没有设置过语言时，按系统语言猜：中文系统选中文，其他选英文。</summary>
    public static string SystemDefault =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? Chinese : English;

    public static void Use(string? lang)
    {
        Lang = lang == English ? English : Chinese;
        _map = IsEnglish ? Load(English) : null;

        // 同一套像素字体，字母完全一样；区别在标点：中文版把 “ ” … 排成全角，英文要用拉丁版
        if (System.Windows.Application.Current is { } app)
            app.Resources["PixelFont"] = new System.Windows.Media.FontFamily(new Uri("pack://application:,,,/"),
                "./Assets/#" + (IsEnglish ? "Fusion Pixel 12px Prop latin" : "Fusion Pixel 12px Prop zh-Hans"));
    }

    private static Dictionary<string, string> Load(string lang)
    {
        var info = System.Windows.Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/lang/{lang}.json"));
        using var stream = info.Stream;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
    }

    /// <summary>当前语言里的写法。没有译文时退回中文，调试时记下来。</summary>
    public static string T(string zh)
    {
        if (_map is null || zh.Length == 0) return zh;
        if (_map.TryGetValue(zh, out var en)) return en;
        Miss(zh);
        return zh;
    }

    public static string T(Handler text) => text.Result();

    /// <summary>并列的几项：中文用顿号，英文用逗号。</summary>
    public static string Join(IEnumerable<string> items) => string.Join(IsEnglish ? ", " : "、", items);

    /// <summary>界面里的日期时间：中文 12-19 14:30，英文 Dec 19, 14:30。</summary>
    public static string Stamp(DateTime at, bool year = false) => IsEnglish
        ? at.ToString(year ? "MMM d, yyyy  HH:mm" : "MMM d, HH:mm", EnCulture)
        : at.ToString(year ? "yyyy-MM-dd HH:mm" : "MM-dd HH:mm");

    /// <summary>按语言二选一，用在不适合查表的地方（比如需要不同布局的数值）。</summary>
    public static T Pick<T>(T zh, T en) => IsEnglish ? en : zh;

    private static void Miss(string key)
    {
        lock (_missing)
            if (_missing.Add(key))
                System.Diagnostics.Debug.WriteLine($"[L] 缺英文：{key}");
    }

    /// <summary>把 $"..." 拆成模板和参数，再按当前语言拼回去。</summary>
    [InterpolatedStringHandler]
    public ref struct Handler
    {
        private readonly StringBuilder _template;
        private readonly StringBuilder _direct;
        private readonly List<(object? Value, string? Format)> _args;

        public Handler(int literalLength, int formattedCount)
        {
            _template = new StringBuilder(literalLength + formattedCount * 3);
            _direct = new StringBuilder(literalLength + formattedCount * 8);
            _args = new List<(object?, string?)>(formattedCount);
        }

        public void AppendLiteral(string s)
        {
            _template.Append(s.Replace("{", "{{").Replace("}", "}}"));
            _direct.Append(s);
        }

        public void AppendFormatted<TValue>(TValue value) => AppendFormatted(value, null);

        public void AppendFormatted<TValue>(TValue value, string? format)
        {
            _template.Append('{').Append(_args.Count).Append('}');
            _args.Add((value, format));
            _direct.Append(Format(value, format, CultureInfo.CurrentCulture));
        }

        public void AppendFormatted<TValue>(TValue value, int alignment, string? format = null)
        {
            string s = Format(value, format, CultureInfo.CurrentCulture);
            AppendFormatted(alignment < 0 ? s.PadRight(-alignment) : s.PadLeft(alignment));
        }

        public void AppendFormatted(string? value) => AppendFormatted<string?>(value, null);

        internal string Result()
        {
            if (_map is null) return _direct.ToString();
            string key = _template.ToString();
            if (_map.TryGetValue(key, out var en)) return Render(en, _args);
            Miss(key);
            return _direct.ToString();
        }
    }

    private static string Format(object? value, string? format, IFormatProvider culture) => value switch
    {
        null => "",
        IFormattable f => f.ToString(format, culture),
        _ => value.ToString() ?? "",
    };

    /// <summary>{0}、{0:日期或数字格式}、{0:单数|复数}；{{ }} 是字面的花括号。</summary>
    private static string Render(string template, List<(object? Value, string? Format)> args)
    {
        var sb = new StringBuilder(template.Length + 16);
        for (int i = 0; i < template.Length; i++)
        {
            char c = template[i];
            if (c == '{' && i + 1 < template.Length && template[i + 1] == '{') { sb.Append('{'); i++; continue; }
            if (c == '}' && i + 1 < template.Length && template[i + 1] == '}') { sb.Append('}'); i++; continue; }
            if (c != '{') { sb.Append(c); continue; }

            int end = template.IndexOf('}', i);
            if (end < 0) { sb.Append(template, i, template.Length - i); break; }
            string inner = template[(i + 1)..end];
            i = end;

            int colon = inner.IndexOf(':');
            string indexText = colon < 0 ? inner : inner[..colon];
            if (!int.TryParse(indexText, out int index) || index < 0 || index >= args.Count) continue;
            var (value, original) = args[index];

            if (colon < 0) { sb.Append(Format(value, original, EnCulture)); continue; }
            string spec = inner[(colon + 1)..];
            int bar = spec.IndexOf('|');
            if (bar >= 0)
            {
                bool one = value is IConvertible conv && Convert.ToDouble(conv, CultureInfo.InvariantCulture) == 1;
                sb.Append(one ? spec[..bar] : spec[(bar + 1)..]);
            }
            else
            {
                sb.Append(Format(value, spec, EnCulture));
            }
        }
        return sb.ToString();
    }
}

/// <summary>XAML 里用：Text="{local:Tr 板子还是空的}"。</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension() { }
    public TrExtension(string text) => Text = text;

    [ConstructorArgument("text")]
    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
