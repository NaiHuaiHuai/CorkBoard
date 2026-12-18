using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CorkBoard;


/// <summary>调用本机 Claude Code（claude -p）。不给任何工具，它只能读提示词并返回文字。</summary>
public static class ClaudeRunner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    /// <summary>依次查找：测试变量、用户设置、PATH、常见安装位置、Claude 桌面版自带的版本。</summary>
    public static string? Locate(string? configured)
    {
        if (Environment.GetEnvironmentVariable("CORKBOARD_CLAUDE") is { Length: > 0 } env && File.Exists(env)) return env;
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;

        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string name in new[] { "claude.exe", "claude.cmd" })
            {
                try
                {
                    string full = Path.Combine(dir.Trim(), name);
                    if (File.Exists(full)) return full;
                }
                catch (ArgumentException) { /* PATH 里的非法片段直接跳过 */ }
            }
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (string p in new[]
                 {
                     Path.Combine(home, ".local", "bin", "claude.exe"),
                     Path.Combine(roaming, "npm", "claude.cmd"),
                     Path.Combine(home, ".claude", "local", "claude.cmd"),
                 })
        {
            if (File.Exists(p)) return p;
        }

        // 桌面版自带的版本在带版本号的目录里，取最新修改的那个
        var roots = new List<string>();
        string dataRoot = Path.Combine(local, "Claude-Data");
        if (Directory.Exists(dataRoot))
            roots.AddRange(Directory.GetDirectories(dataRoot, "claude_*").Select(d => Path.Combine(d, "claude-code")));
        roots.Add(Path.Combine(roaming, "Claude", "claude-code"));

        return roots.Where(Directory.Exists)
            .SelectMany(r => SafeFiles(r))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static IEnumerable<string> SafeFiles(string root)
    {
        try
        {
            return Directory.EnumerateFiles(root, "claude.exe", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 3,
                IgnoreInaccessible = true,
            }).ToList();
        }
        catch (IOException) { return Array.Empty<string>(); }
    }

    /// <summary>打开一个控制台窗口，让用户自己完成登录。</summary>
    public static void OpenLogin(string exe)
    {
        Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{exe}\" auth login\"") { UseShellExecute = true });
    }

    /// <summary>运行一次，返回 Claude 输出的 JSON 文本。</summary>
    public static async Task<string> RunAsync(string exe, string prompt, string schema, string cwd, CancellationToken cancel)
    {
        var psi = new ProcessStartInfo
        {
            WorkingDirectory = cwd,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        const string flags = "-p --output-format json --tools \"\" --no-session-persistence --setting-sources \"\" --strict-mcp-config --disable-slash-commands";
        if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            // cmd 对引号的处理不可靠，这里不传 schema，靠提示词约束格式、再由解析兜底
            psi.FileName = "cmd.exe";
            psi.Arguments = $"/c \"\"{exe}\" {flags}\"";
        }
        else
        {
            psi.FileName = exe;
            psi.Arguments = $"{flags} --json-schema \"{schema.Replace("\"", "\\\"")}\"";
        }

        // 去掉 API Key，确保用的是 Claude 套餐的登录状态，不会另外按量计费
        psi.Environment.Remove("ANTHROPIC_API_KEY");
        psi.Environment.Remove("CLAUDECODE");
        foreach (string key in psi.Environment.Keys.Where(k => k.StartsWith("CLAUDE_CODE_", StringComparison.OrdinalIgnoreCase)).ToList())
            psi.Environment.Remove(key);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(Timeout);

        using var process = new Process { StartInfo = psi };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new AiException(L.T($"无法启动 Claude：{ex.Message}")); }

        using var kill = timeout.Token.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        });

        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.StandardInput.WriteAsync(prompt);
            process.StandardInput.Close();
        }
        catch (IOException) { /* 进程已提前退出，退出结果在下面处理 */ }

        await process.WaitForExitAsync(CancellationToken.None);
        string output = await stdout;
        string error = await stderr;

        cancel.ThrowIfCancellationRequested();
        if (timeout.IsCancellationRequested) throw new AiException(L.T("Claude 超过 5 分钟没有返回，已停止"));

        return ReadEnvelope(output, error, process.ExitCode);
    }

    /// <summary>解析 --output-format json 的外层结果，取出真正的内容。</summary>
    public static string ReadEnvelope(string output, string error, int exitCode)
    {
        string trimmed = output.Trim();
        if (trimmed.Length == 0)
        {
            string message = error.Trim();
            bool login = IsLoginProblem(message);
            throw new AiException(message.Length > 0 ? message : L.T($"Claude 没有输出（退出码 {exitCode}）"), login);
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out var type) && type.GetString() == "result")
            {
                string result = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() ?? "" : "";
                if (root.TryGetProperty("is_error", out var isError) && isError.ValueKind == JsonValueKind.True)
                    throw new AiException(result.Length > 0 ? result : L.T("Claude 返回了错误"), IsLoginProblem(result));
                if (root.TryGetProperty("structured_output", out var structured) && structured.ValueKind == JsonValueKind.Object)
                    return structured.GetRawText();
                return result;
            }
            return trimmed;
        }
        catch (JsonException)
        {
            return trimmed;
        }
    }

    private static bool IsLoginProblem(string text) =>
        text.Contains("Not logged in", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("/login", StringComparison.OrdinalIgnoreCase);
}
