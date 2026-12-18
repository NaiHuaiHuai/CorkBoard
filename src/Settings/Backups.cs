using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace CorkBoard;

/// <summary>一份备份：数据目录里 backups 文件夹下的一个 zip。</summary>
public sealed record BackupInfo(string Path, DateTime At, long Size, string Reason);

/// <summary>
/// 自动备份：每天第一次打开（以及开着过了零点）时，把所有木板文件和图片打成一个 zip，保留最近几份。
/// API Key（keys.dat）不进备份。恢复前会先把当前状态也备份一份，恢复错了还能换回来。
/// </summary>
public static class Backups
{
    public const int Keep = 10;
    public const string Auto = "auto", Manual = "manual", BeforeRestore = "before-restore";

    private static Timer? _timer;
    private static readonly object Gate = new();

    public static string Folder(string dataDir) => Path.Combine(dataDir, "backups");

    /// <summary>启动时在后台检查一次，之后每小时检查一次（开着过了零点也会备份）。</summary>
    public static void Start(Store store)
    {
        _timer = new Timer(_ =>
        {
            try { if (!HasToday(store.Dir)) Create(store.Dir, Auto); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { /* 下次再试 */ }
        }, null, TimeSpan.FromSeconds(3), TimeSpan.FromHours(1));
    }

    private static bool HasToday(string dataDir) => List(dataDir).Any(b => b.At.Date == DateTime.Today);

    public static List<BackupInfo> List(string dataDir)
    {
        string folder = Folder(dataDir);
        if (!Directory.Exists(folder)) return new();
        var list = new List<BackupInfo>();
        foreach (string file in Directory.EnumerateFiles(folder, "corkboard-*.zip"))
        {
            var m = Regex.Match(Path.GetFileName(file), @"^corkboard-(\d{8}-\d{6})(?:-([a-z-]+))?\.zip$");
            if (!m.Success || !DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out var at)) continue;
            list.Add(new BackupInfo(file, at, new FileInfo(file).Length, m.Groups[2].Success ? m.Groups[2].Value : Auto));
        }
        return list.OrderByDescending(b => b.At).ToList();
    }

    /// <summary>数据目录里要备份的文件：所有木板 JSON（含已删除木板留下的文件）和 images 里的图片。</summary>
    private static IEnumerable<(string Full, string Entry)> Sources(string dataDir)
    {
        foreach (string file in Directory.EnumerateFiles(dataDir, "*.json"))
            yield return (file, Path.GetFileName(file));
        string images = PhotoStore.Folder(dataDir);
        if (Directory.Exists(images))
            foreach (string file in Directory.EnumerateFiles(images))
                yield return (file, "images/" + Path.GetFileName(file));
    }

    public static BackupInfo Create(string dataDir, string reason)
    {
        lock (Gate)
        {
            string folder = Folder(dataDir);
            Directory.CreateDirectory(folder);
            var at = DateTime.Now;
            string name = $"corkboard-{at:yyyyMMdd-HHmmss}{(reason == Auto ? "" : "-" + reason)}.zip";
            string path = Path.Combine(folder, name);
            string tmp = path + ".tmp";
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                foreach (var (full, entry) in Sources(dataDir))
                {
                    // 主程序可能正在替换这个文件：读不到就重试一下
                    byte[]? bytes = null;
                    for (int i = 0; i < 5 && bytes is null; i++)
                    {
                        try
                        {
                            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            using var memory = new MemoryStream();
                            stream.CopyTo(memory);
                            bytes = memory.ToArray();
                        }
                        catch (FileNotFoundException) { break; }
                        catch (IOException) { Thread.Sleep(100); }
                    }
                    if (bytes is null) continue;
                    // 图片本来就是压缩过的，不再压
                    var level = entry.StartsWith("images/") ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                    using var target = zip.CreateEntry(entry, level).Open();
                    target.Write(bytes);
                }
            }
            File.Move(tmp, path, overwrite: true);
            Prune(dataDir);
            return new BackupInfo(path, at, new FileInfo(path).Length, reason);
        }
    }

    private static void Prune(string dataDir)
    {
        foreach (var old in List(dataDir).Skip(Keep))
        {
            try { File.Delete(old.Path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>备份里有几块木板、几张图片，列表上显示用。</summary>
    public static (int Boards, int Images) Describe(BackupInfo backup)
    {
        try
        {
            using var zip = ZipFile.OpenRead(backup.Path);
            int boards = zip.Entries.Count(e => IsBoardFile(e.FullName));
            int images = zip.Entries.Count(e => e.FullName.StartsWith("images/"));
            return (boards, images);
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { return (0, 0); }
    }

    private static bool IsBoardFile(string name) =>
        Regex.IsMatch(name, @"^board(-[0-9a-f]+)?\.json$");

    /// <summary>
    /// 用备份替换当前数据。先把当前状态备份一份；备份文件不对（没有 board.json、路径异常）时什么都不动。
    /// 调用前要先冻结 Store，恢复后需要重启软件。
    /// </summary>
    public static void Restore(string dataDir, BackupInfo backup)
    {
        lock (Gate)
        {
            string staging = Path.Combine(dataDir, "restore-staging");
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(Path.Combine(staging, "images"));

            using (var zip = ZipFile.OpenRead(backup.Path))
            {
                if (zip.GetEntry("board.json") is null) throw new InvalidDataException(L.T("备份里没有 board.json"));
                foreach (var entry in zip.Entries)
                {
                    // 只接受顶层的 .json 和 images/ 下的文件，防止路径跳出数据目录
                    string name = entry.FullName;
                    bool json = Regex.IsMatch(name, @"^[\w.-]+\.json$");
                    bool image = Regex.IsMatch(name, @"^images/[\w.-]+$");
                    if (!json && !image) continue;
                    entry.ExtractToFile(Path.Combine(staging, name.Replace('/', Path.DirectorySeparatorChar)));
                }
            }
        }

        Create(dataDir, BeforeRestore);

        lock (Gate)
        {
            string staging = Path.Combine(dataDir, "restore-staging");
            foreach (string file in Directory.EnumerateFiles(dataDir, "*.json")) File.Delete(file);
            foreach (string file in Directory.EnumerateFiles(dataDir, "*.json.bak")) File.Delete(file);
            string images = PhotoStore.Folder(dataDir);
            if (Directory.Exists(images)) Directory.Delete(images, true);

            foreach (string file in Directory.EnumerateFiles(staging, "*.json"))
                File.Move(file, Path.Combine(dataDir, Path.GetFileName(file)));
            Directory.Move(Path.Combine(staging, "images"), images);
            Directory.Delete(staging, true);
        }
    }
}
