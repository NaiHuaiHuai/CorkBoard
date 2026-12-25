using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;

namespace CorkBoard;

public enum ItemState { Open, Done, Struck }

/// <summary>待整理的原始便签。</summary>
public sealed class Note
{
    public string Id { get; set; } = NewId.Make();
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public int Color { get; set; }
    public double X { get; set; } = -1;
    public double Y { get; set; } = -1;

    /// <summary>夹子里的便签整理后不会移走，靠这个标记避免下次重复发送。</summary>
    public DateTime? OrganizedAt { get; set; }

    /// <summary>夹子里的图片页：图片文件名（在 images 文件夹里），Text 是说明。普通便签为 null，不写进文件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Image { get; set; }

    /// <summary>图片页取回板上时恢复的相片宽度。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ImageWidth { get; set; }

    /// <summary>能发给 AI 整理的：普通便签，或写了说明的图片页（只发说明文字）。</summary>
    public bool Sendable() => Image is null || Text.Trim().Length > 0;
}

/// <summary>清单上的一条。</summary>
public sealed class Item
{
    public string Id { get; set; } = NewId.Make();
    public string Text { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Code { get; set; } = "";
    public string Project { get; set; } = "";
    public string Priority { get; set; } = "normal";
    public ItemState State { get; set; } = ItemState.Open;
    public List<string> SourceNoteIds { get; set; } = new();

    /// <summary>所在的大标题（一张清单里可以分几段）。不分段时为 null，不写进文件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Section { get; set; }
}

/// <summary>整理后贴在板上的一张清单。</summary>
public sealed class Sheet
{
    public string Id { get; set; } = NewId.Make();
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "other";
    public double X { get; set; } = -1;
    public double Y { get; set; } = -1;
    public List<Item> Items { get; set; } = new();

    /// <summary>收进抽屉的时间；在板上时为 null，不写进文件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? StoredAt { get; set; }

    /// <summary>每一条都勾掉或划掉了。</summary>
    public bool AllDone() => Items.Count > 0 && Items.All(i => i.State != ItemState.Open);
}

/// <summary>一次整理改了什么，撤销时只回退这些，之后的勾选不受影响。</summary>
public sealed class OrganizeRecord
{
    public DateTime At { get; set; } = DateTime.Now;
    public string Summary { get; set; } = "";
    public List<string> AddedSheetIds { get; set; } = new();
    public List<string> AddedItemIds { get; set; } = new();
    public List<string> ArchivedNoteIds { get; set; } = new();
    public List<string> OrganizedNoteIds { get; set; } = new();

    /// <summary>本次整理新增的图钉连线 ID（撤销时一并拆掉）。没用过时为 null。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? AddedLinkIds { get; set; }

    /// <summary>本次整理因便签归档而被移除的原连线（撤销时恢复）。没用过时为 null。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BoardLink>? ArchivedLinks { get; set; }
}

/// <summary>钉在板上的一张图片。图片文件复制在数据目录的 images 文件夹里，这里只记文件名。</summary>
public sealed class Photo
{
    public string Id { get; set; } = NewId.Make();
    public string File { get; set; } = "";
    public string Caption { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>图片在板上显示的宽度（逻辑单位），高度按比例算。</summary>
    public double Width { get; set; } = 260;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>一段胶带，把两张清单粘在一起。粘在一起的清单会整组移动。</summary>
public sealed class Tape
{
    public string Id { get; set; } = NewId.Make();
    public string A { get; set; } = "";
    public string B { get; set; } = "";
}

/// <summary>一根绕在两枚图钉之间的连线，用来把便签/清单/夹子/图片串成思维导图或思维链。</summary>
public sealed class BoardLink
{
    public string Id { get; set; } = NewId.Make();
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    /// <summary>线色：red / blue / yellow / green / ink。</summary>
    public string Color { get; set; } = "red";
    /// <summary>可选的关系标签（如：导致、下一步、参考、分支）。</summary>
    public string Label { get; set; } = "";
    /// <summary>是否带方向箭头。默认 true，方便表达思维链与因果顺序。</summary>
    public bool Directed { get; set; } = true;
}

/// <summary>板面视口状态：世界原点在视口内的偏移与缩放比例。</summary>
public sealed class BoardCamera
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Zoom { get; set; } = 1;
}

/// <summary>板面元素摆放判断：兼容旧版以 (-1, -1) 表示未摆放，同时允许大底板自由使用负坐标。</summary>
public static class BoardPlacement
{
    public static bool IsUnplaced(double x, double y) => x == -1 && y == -1;

    /// <summary>避免手动拖放恰好停在 (-1, -1) 而被误判为“未摆放”。</summary>
    public static (double X, double Y) SafeCoords(double x, double y) =>
        x == -1 && y == -1 ? (0, -1) : (x, y);
}

/// <summary>钉在板上的夹子，把同主题的便签夹在一起。</summary>
public sealed class Clip
{
    public string Id { get; set; } = NewId.Make();
    public string Title { get; set; } = "";
    public int Color { get; set; }
    public double X { get; set; } = -1;
    public double Y { get; set; } = -1;
    public List<Note> Notes { get; set; } = new();

    /// <summary>能发给 AI 整理的页（没写说明的图片页不发）。</summary>
    public List<Note> SendableNotes() => Notes.Where(n => n.Sendable()).ToList();
}

public sealed class BoardData
{
    public List<Note> Inbox { get; set; } = new();
    public List<Sheet> Sheets { get; set; } = new();
    public List<Clip> Clips { get; set; } = new();

    /// <summary>
    /// 把清单粘在一起的胶带。没用过胶带时保持为空、不写进文件，
    /// 这样旧数据文件的内容不会因为新功能而变化。
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Tape>? Tapes { get; set; }

    /// <summary>钉在板上的图片。同样没用过就不写进文件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Photo>? Photos { get; set; }

    /// <summary>图钉缠线构成的思维导图/思维链连线。没用过就不写进文件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BoardLink>? Links { get; set; }

    /// <summary>板面视口（平移与缩放）。未平移缩放时为 null，不写进文件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BoardCamera? Camera { get; set; }

    /// <summary>收进抽屉的清单（通常是做完了的）。没用过抽屉就不写进文件。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Sheet>? Drawer { get; set; }

    /// <summary>改过的快捷键（只在原来那块板的文件里）。没改过就不写。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Shortcuts { get; set; }

    /// <summary>新手教程最后勾了“不再显示”。没勾过就不写（每次打开都显示）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TutorialOff { get; set; }

    /// <summary>界面语言（zh-Hans / en）。第一次打开时在语言页选，选之前不写。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Language { get; set; }
    public string AiProvider { get; set; } = AiProviders.ClaudeCodeId;
    public Dictionary<string, string> AiModels { get; set; } = new();
    public Dictionary<string, string> AiUrls { get; set; } = new();
    public Dictionary<string, string> AiAuthModes { get; set; } = new();
    public ModifierKeys HotkeyMods { get; set; } = Hotkeys.DefaultMods;
    public Key HotkeyKey { get; set; } = Hotkeys.DefaultKey;
    public List<Note> Archive { get; set; } = new();
    public List<OrganizeRecord> History { get; set; } = new();
    public string Rules { get; set; } = "";
    public string ClaudePath { get; set; } = "";
    public int Material { get; set; }
}

public static class NewId
{
    public static string Make() => Guid.NewGuid().ToString("N")[..8];
}

/// <summary>索引里的一块木板。第一块（Id 为 main）就是原来的 board.json。</summary>
public sealed class BoardInfo
{
    public string Id { get; set; } = NewId.Make();
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    public int Color { get; set; }
}

public sealed class BoardIndex
{
    public List<BoardInfo> Boards { get; set; } = new();
    public string CurrentId { get; set; } = Store.MainId;
}

/// <summary>
/// 读写木板数据。每块木板一个文件；原来的 board.json 保持原样，还兼放全局设置（AI、快捷键、整理规则）。
/// 写文件前先比较内容，没有变化就不写，所以不碰设置时原文件连字节都不会变。
/// 先写临时文件再替换，写入中断也不会损坏原数据。
/// </summary>
public sealed class Store
{
    public const string MainId = "main";
    private const string MainFile = "board.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Dir { get; }
    private string IndexPath => Path.Combine(Dir, "boards.json");

    /// <summary>原来的那块板，也是全局设置的来源。</summary>
    public BoardData Main { get; private set; } = new();

    /// <summary>当前显示的木板。在第一块板上时和 Main 是同一个对象。</summary>
    public BoardData Data { get; private set; } = new();

    public BoardIndex Index { get; private set; } = new();
    public BoardInfo Current => Index.Boards.First(b => b.Id == Index.CurrentId);
    public KeyStore Keys { get; }

    /// <summary>启动时读取失败留下的提示，界面显示一次。读取时语言还没定，所以等显示时再翻译。</summary>
    public string? LoadWarning => _loadWarning?.Invoke();
    private Func<string>? _loadWarning;

    /// <summary>每个文件最后一次写入（或读到）的内容，用来判断有没有变化。</summary>
    private readonly Dictionary<string, string> _written = new();

    public Store()
    {
        if (Environment.GetEnvironmentVariable("CORKBOARD_DATA") is { Length: > 0 } custom)
        {
            Dir = custom;
        }
        else
        {
            // 放在用户目录，不放 AppData：从 MSIX 应用（比如 Claude 桌面版）里启动时，
            // 写 AppData 会被重定向到它的私有目录，双击打开就读不到同一份数据了
            Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".corkboard");
            MigrateOldData(Dir);
        }
        Directory.CreateDirectory(Dir);
        PhotoStore.DataDir = Dir;
        Keys = new KeyStore(Dir);

        Main = LoadFile(MainFile);
        L.Use(Main.Language ?? L.SystemDefault);
        LoadIndex();
        Data = Index.CurrentId == MainId ? Main : LoadFile(Current.File);
        PhotoStore.CleanUp(Dir);
    }

    /// <summary>
    /// 第一次用新位置时，把旧位置的数据复制过来。旧文件保留不动。
    /// 如果多个旧位置都有数据，取最近修改的那份，其余的不合并。
    /// </summary>
    private static void MigrateOldData(string target)
    {
        if (File.Exists(Path.Combine(target, "board.json"))) return;

        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CorkBoard"),
        };
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (Directory.Exists(packages))
            candidates.AddRange(Directory.GetDirectories(packages, "Claude_*")
                .Select(d => Path.Combine(d, "LocalCache", "Roaming", "CorkBoard")));

        string? source = candidates
            .Where(d => File.Exists(Path.Combine(d, "board.json")))
            .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "board.json")))
            .FirstOrDefault();
        if (source is null) return;

        Directory.CreateDirectory(target);
        // Key 先复制：board.json 是“迁移完成”的标记，放到最后
        foreach (string name in new[] { "keys.dat", "board.json.bak", "board.json" })
        {
            string from = Path.Combine(source, name);
            if (File.Exists(from)) File.Copy(from, Path.Combine(target, name), overwrite: false);
        }
    }

    // ---------- 木板索引 ----------

    private void LoadIndex()
    {
        try
        {
            if (File.Exists(IndexPath))
                Index = JsonSerializer.Deserialize<BoardIndex>(File.ReadAllText(IndexPath, Encoding.UTF8), Options) ?? new();
        }
        catch (JsonException)
        {
            // 索引坏了不影响各块板自己的文件：只能先回到原来那块，其他板的文件都还在
            Index = new BoardIndex();
            _loadWarning = () => L.T("木板列表文件损坏，暂时只显示原来的木板，其他木板的数据文件仍在数据目录里");
        }

        // 原来那块板永远在第一位；还没建过新板时，索引只存在于内存里，不写文件
        if (Index.Boards.All(b => b.Id != MainId))
            Index.Boards.Insert(0, new BoardInfo { Id = MainId, Name = L.T("软木板"), File = MainFile });
        Index.Boards.RemoveAll(b => b.Id != MainId && string.IsNullOrWhiteSpace(b.File));
        if (Index.Boards.All(b => b.Id != Index.CurrentId)) Index.CurrentId = MainId;
    }

    /// <summary>第一次选好语言：记下来，没建过新木板时第一块板的名字也跟着换。</summary>
    public void SetLanguage(string lang)
    {
        Main.Language = lang;
        L.Use(lang);
        if (!File.Exists(IndexPath))
            Index.Boards.First(b => b.Id == MainId).Name = L.T("软木板");
        Save();
    }

    private void SaveIndex() => WriteIfChanged(IndexPath, JsonSerializer.Serialize(Index, Options));

    public void Switch(string id)
    {
        if (id == Index.CurrentId || Index.Boards.All(b => b.Id != id)) return;
        Save();
        Index.CurrentId = id;
        Data = id == MainId ? Main : LoadFile(Current.File);
        SaveIndex();
    }

    public BoardInfo Create(string name)
    {
        int count = Index.Boards.Count;
        var info = new BoardInfo { Name = name, Color = count % 4 };
        info.File = $"board-{info.Id}.json";
        Index.Boards.Add(info);
        // 新板换一种材质，一眼就能和别的板区分开
        WriteData(info.File, new BoardData { Material = count % Pixel.MaterialNames.Length });
        SaveIndex();
        return info;
    }

    public void Rename(string id, string name)
    {
        var info = Index.Boards.FirstOrDefault(b => b.Id == id);
        if (info is null || name.Length == 0) return;
        info.Name = name;
        SaveIndex();
    }

    /// <summary>删除一块新建的木板。原来那块不能删。数据文件只改名保留，不真的删掉。</summary>
    public string? Delete(string id)
    {
        if (id == MainId) return null;
        var info = Index.Boards.FirstOrDefault(b => b.Id == id);
        if (info is null) return null;
        if (Index.CurrentId == id) Switch(MainId);

        Index.Boards.Remove(info);
        SaveIndex();
        string from = Path.Combine(Dir, info.File);
        string kept = Path.Combine(Dir, $"{Path.GetFileNameWithoutExtension(info.File)}.deleted-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        if (File.Exists(from)) File.Move(from, kept);
        return kept;
    }

    /// <summary>只读地看一块木板的内容（搜索用），不切换过去。读不到就当是空的。</summary>
    public BoardData Peek(BoardInfo info)
    {
        if (info.Id == Index.CurrentId) return Data;
        if (info.Id == MainId) return Main;
        TryRead(Path.Combine(Dir, info.File), out var data);
        return data;
    }

    /// <summary>给木板列表显示数量用；读不到就当是空的。</summary>
    public (int Notes, int Sheets, int Clips) Counts(BoardInfo info)
    {
        BoardData? data = info.Id == Index.CurrentId ? Data : info.Id == MainId ? Main : null;
        if (data is null)
            TryRead(Path.Combine(Dir, info.File), out data);
        return (data.Inbox.Count + data.Clips.Sum(c => c.Notes.Count), data.Sheets.Count, data.Clips.Count);
    }

    // ---------- 读写 ----------

    private BoardData LoadFile(string name)
    {
        string path = Path.Combine(Dir, name);
        if (!File.Exists(path)) return new BoardData();
        if (TryRead(path, out var data))
        {
            _written[path] = File.ReadAllText(path, Encoding.UTF8);
            return data;
        }

        // 文件坏了：留一份现场，再尝试备份，绝不直接覆盖
        string keep = Path.Combine(Dir, $"{Path.GetFileNameWithoutExtension(name)}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.Copy(path, keep, true);
        if (TryRead(path + ".bak", out var backup))
        {
            _loadWarning = () => L.T("数据文件损坏，已从备份恢复");
            return backup;
        }
        string kept = Path.GetFileName(keep);
        _loadWarning = () => L.T($"数据文件损坏，原文件保留在 {kept}");
        return new BoardData();
    }

    private static bool TryRead(string path, out BoardData data)
    {
        data = new BoardData();
        try
        {
            if (!File.Exists(path)) return false;
            var parsed = JsonSerializer.Deserialize<BoardData>(File.ReadAllText(path, Encoding.UTF8), Options);
            if (parsed is null) return false;
            data = parsed;
            return true;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>保存当前木板和全局设置。内容没变的文件不会被写。</summary>
    /// <summary>恢复备份时设为 true：之后什么都不再写，等软件重启。</summary>
    public bool Frozen { get; set; }

    public void Save()
    {
        WriteData(MainFile, Main);
        if (!ReferenceEquals(Data, Main)) WriteData(Current.File, Data);
    }

    private void WriteData(string name, BoardData data) =>
        WriteIfChanged(Path.Combine(Dir, name), JsonSerializer.Serialize(data, Options));

    private void WriteIfChanged(string path, string json)
    {
        if (Frozen) return;
        if (_written.TryGetValue(path, out string? last) && last == json) return;
        if (!_written.ContainsKey(path) && File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == json)
        {
            _written[path] = json;
            return;
        }

        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
        else File.Move(tmp, path);
        _written[path] = json;
    }
}
