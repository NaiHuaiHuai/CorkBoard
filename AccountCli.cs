using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CorkBoard;

/// <summary>
/// 用各家官方命令行工具的账号登录来整理（ChatGPT 用 Codex，Grok 用 Grok Build）。
/// 这些工具本身是能读写文件、执行命令的编程助手，所以有三层限制：
/// 1. 启动参数关掉工具（Windows 上的沙盒不可靠，不能只靠它）；
/// 2. 在空的临时目录里运行，用完就删；
/// 3. 运行时检查事件流，只要出现白名单外的工具，立刻终止并丢弃结果。
///    工具会自动更新，今天有效的参数以后可能失效，第 3 层就是防这个。
/// </summary>
public static class AccountCli
{
    public const string CodexId = "chatgpt";
    public const string GrokId = "grok";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(5);

    public static bool Supports(string id) => id is CodexId or GrokId;

    public static string ToolName(string id) => id == CodexId ? "Codex CLI" : "Grok Build";

    public static string InstallCommand(string id) => id == CodexId
        ? "npm install -g @openai/codex"
        : "irm https://x.ai/cli/install.ps1 | iex";

    public static string? Locate(string id) => id == CodexId ? LocateCodex() : LocateGrok();

    private static string? LocateGrok()
    {
        if (Environment.GetEnvironmentVariable("CORKBOARD_GROK") is { Length: > 0 } env && File.Exists(env)) return env;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string direct = Path.Combine(home, ".grok", "bin", "grok.exe");
        return File.Exists(direct) ? direct : FindOnPath("grok.exe");
    }

    private static string? LocateCodex()
    {
        if (Environment.GetEnvironmentVariable("CORKBOARD_CODEX") is { Length: > 0 } env && File.Exists(env)) return env;

        // 优先直接用本体 exe，绕开 npm 的 .cmd 外壳和 cmd 的引号问题
        const string native = @"node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin\codex.exe";
        foreach (string npm in NpmDirs())
        {
            string exe = Path.Combine(npm, native);
            if (File.Exists(exe)) return exe;
            string shim = Path.Combine(npm, "codex.cmd");
            if (File.Exists(shim)) return shim;
        }
        return FindOnPath("codex.exe") ?? FindOnPath("codex.cmd");
    }

    /// <summary>从 Claude 桌面版里装的工具会落在它的 MSIX 目录，也一起找。</summary>
    private static IEnumerable<string> NpmDirs()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm");
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (!Directory.Exists(packages)) yield break;
        foreach (string dir in Directory.GetDirectories(packages, "Claude_*"))
            yield return Path.Combine(dir, "LocalCache", "Roaming", "npm");
    }

    private static string? FindOnPath(string file)
    {
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string full = Path.Combine(dir.Trim(), file);
                if (File.Exists(full)) return full;
            }
            catch (ArgumentException) { /* PATH 里的非法片段直接跳过 */ }
        }
        return null;
    }

    /// <summary>打开一个控制台窗口，让用户自己完成登录。</summary>
    public static void OpenLogin(string exe)
    {
        Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{exe}\" login\"") { UseShellExecute = true });
    }

    /// <summary>问工具自己是否已登录。查询失败时返回 false。</summary>
    public static async Task<bool> IsLoggedInAsync(string id, string exe, CancellationToken cancel)
    {
        var psi = BaseStartInfo(exe, id == CodexId ? new[] { "login", "status" } : new[] { "models" }, Path.GetTempPath());
        using var process = new Process { StartInfo = psi };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception) { return false; }

        process.StandardInput.Close();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancel);
        Task<string> stderr = process.StandardError.ReadToEndAsync(cancel);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            cancel.ThrowIfCancellationRequested();
            return false;
        }
        string text = await stdout + await stderr;
        return process.ExitCode == 0 && !IsLoginProblem(text);
    }

    public static async Task<string> RunAsync(string id, string name, string exe, string? model, string prompt, CancellationToken cancel)
    {
        // 工作目录必须是空的：这里不能放便签、Key 或任何东西
        string root = Path.Combine(Path.GetTempPath(), "corkboard-" + Guid.NewGuid().ToString("N"));
        string work = Path.Combine(root, "work");
        Directory.CreateDirectory(work);
        try
        {
            return id == CodexId
                ? await RunStreamAsync(name, exe, CodexArgs(model), work, stdin: prompt, CodexReader(), cancel)
                : await RunGrokAsync(name, exe, model, root, work, prompt, cancel);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 临时目录，删不掉也不影响 */ }
        }
    }

    private static async Task<string> RunGrokAsync(string name, string exe, string? model, string root, string work, string prompt, CancellationToken cancel)
    {
        string promptFile = Path.Combine(root, "prompt.txt");
        await File.WriteAllTextAsync(promptFile, prompt, new UTF8Encoding(false), cancel);
        return await RunStreamAsync(name, exe, GrokArgs(model, work, promptFile), work, stdin: null, GrokReader(), cancel);
    }

    // ---------- 启动参数（都经过实测，改动前要重新做权限测试） ----------

    private static List<string> CodexArgs(string? model)
    {
        var args = new List<string>
        {
            "exec", "--json", "--ephemeral", "--skip-git-repo-check",
            "--sandbox", "read-only", "--ignore-user-config", "--ignore-rules",
            "-c", "web_search=disabled", "-c", "forced_login_method=chatgpt",
        };
        // Codex 没有“零工具”模式，只能把能关的都关掉；剩下的声明调用时会失败
        foreach (string feature in new[]
                 {
                     "shell_tool", "unified_exec", "apps", "plugins", "multi_agent", "image_generation", "view_image",
                     "skill_search", "workspace_dependencies", "sleep_tool", "tool_suggest", "memories",
                     "code_mode_host", "code_mode_interrupt", "goals", "incremental_tools", "deferred_tool_world_state",
                 })
        {
            args.Add("--disable");
            args.Add(feature);
        }
        if (!string.IsNullOrWhiteSpace(model)) { args.Add("--model"); args.Add(model); }
        return args;
    }

    private static List<string> GrokArgs(string? model, string work, string promptFile)
    {
        // --tools 必须填一个存在的工具才算白名单，填不存在的名字或留空都不生效
        var args = new List<string>
        {
            "--output-format", "streaming-json", "--permission-mode", "dontAsk",
            "--disable-web-search", "--no-subagents", "--no-plan", "--sandbox", "read-only",
            "--tools", "todo_write", "--disallowed-tools", "search_tool,use_tool",
            "--max-turns", "3", "--cwd", work, "--prompt-file", promptFile,
        };
        foreach (string rule in new[] { "Read", "Grep", "Bash", "Edit", "WebFetch", "WebSearch", "MCPTool" })
        {
            args.Add("--deny");
            args.Add(rule);
        }
        if (!string.IsNullOrWhiteSpace(model)) { args.Add("--model"); args.Add(model); }
        return args;
    }

    // ---------- 读事件流：取回答，并盯住工具调用 ----------

    private sealed class StreamState
    {
        public readonly StringBuilder Text = new();
        public string? Violation;
        public string? Error;
    }

    private static Action<JsonElement, StreamState> CodexReader() => (root, state) =>
    {
        string type = Str(root, "type");
        if (type == "error") state.Error = Str(root, "message");
        if (type == "turn.failed" && root.TryGetProperty("error", out var failed)) state.Error = Str(failed, "message");
        if (type is not ("item.started" or "item.completed") || !root.TryGetProperty("item", out var item)) return;

        string kind = Str(item, "type");
        switch (kind)
        {
            case "agent_message":
                // 只留最后一条，前面的是“我来看看”之类的过渡语
                if (type == "item.completed") { state.Text.Clear(); state.Text.Append(Str(item, "text")); }
                break;
            case "reasoning":
            case "error": // 启动时关于代码模式已关闭的提示，属于预期
                break;
            default:
                state.Violation = kind;
                break;
        }
    };

    private static Action<JsonElement, StreamState> GrokReader() => (root, state) =>
    {
        switch (Str(root, "type"))
        {
            case "text":
                state.Text.Append(Str(root, "data"));
                break;
            case "available_commands":
                // 工具列表多出任何东西，说明参数失效了（比如工具更新后行为变了）
                if (root.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Array)
                    foreach (var tool in tools.EnumerateArray())
                        if (tool.GetString() is { } t && t != "todo_write") state.Violation = t;
                break;
            case "tool_call":
                string name = Str(root, "toolName");
                if (name != "todo_write") state.Violation = name.Length > 0 ? name : L.T("未知工具");
                break;
        }
    };

    private static string Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static async Task<string> RunStreamAsync(string name, string exe, List<string> args, string work, string? stdin, Action<JsonElement, StreamState> reader, CancellationToken cancel)
    {
        var psi = BaseStartInfo(exe, args, work);
        using var process = new Process { StartInfo = psi };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new AiException(L.T($"无法启动 {name} 的命令行工具：{ex.Message}"), needsSetup: true); }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(RunTimeout);
        using var kill = timeout.Token.Register(() => Kill(process));

        Task<string> stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            if (stdin is not null) await process.StandardInput.WriteAsync(stdin);
            process.StandardInput.Close();
        }
        catch (IOException) { /* 进程已提前退出，退出结果在下面处理 */ }

        var state = new StreamState();
        string? line;
        while ((line = await process.StandardOutput.ReadLineAsync(CancellationToken.None)) is not null)
        {
            if (line.Length == 0 || line[0] != '{') continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                reader(doc.RootElement, state);
            }
            catch (JsonException) { continue; }

            if (state.Violation is not null)
            {
                Kill(process);
                break;
            }
        }

        await process.WaitForExitAsync(CancellationToken.None);
        string error = await stderr;

        cancel.ThrowIfCancellationRequested();
        // 优先判断：出现过白名单外的工具，无论有没有回答都不能用
        if (state.Violation is not null)
            throw new AiException(L.T($"{name} 试图使用工具“{state.Violation}”，软木板已立即停止并丢弃了这次结果。可能是工具更新后改变了行为，或者你给它单独配置过 MCP 服务。可以改用 API Key。"));
        if (timeout.IsCancellationRequested) throw new AiException(L.T($"{name} 超过 5 分钟没有返回，已停止"));

        string detail = (state.Error ?? "") + "\n" + error;
        if (IsLoginProblem(detail))
            throw new AiException(L.T($"{name} 的账号还没有登录，或者登录已过期。"), notLoggedIn: true);

        string text = state.Text.ToString().Trim();
        if (text.Length == 0)
        {
            string shown = (state.Error ?? error).Trim();
            if (shown.Length > 300) shown = shown[..300] + "…";
            throw new AiException(shown.Length > 0 ? L.T($"{name} 没有返回内容：{shown}") : L.T($"{name} 没有返回内容，请再试一次。"));
        }
        return text;
    }

    private static bool IsLoginProblem(string text) =>
        text.Contains("not logged in", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("not signed in", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("please sign in", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("codex login", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("grok login", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("401 Unauthorized", StringComparison.OrdinalIgnoreCase);

    private static ProcessStartInfo BaseStartInfo(string exe, IEnumerable<string> args, string work)
    {
        var psi = new ProcessStartInfo
        {
            WorkingDirectory = work,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            // npm 外壳只能经过 cmd。这里的参数都是代码里写死的，路径用引号包住
            psi.FileName = "cmd.exe";
            psi.Arguments = "/c \"\"" + exe + "\" " + string.Join(" ", args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a)) + "\"";
        }
        else
        {
            psi.FileName = exe;
            foreach (string arg in args) psi.ArgumentList.Add(arg);
        }

        // 去掉 API Key，确保走的是账号登录，不会悄悄改成按量计费
        foreach (string key in new[] { "OPENAI_API_KEY", "CODEX_API_KEY", "XAI_API_KEY", "GROK_API_KEY" })
            psi.Environment.Remove(key);

        // Grok 默认会读 Claude 和 Cursor 的配置，把里面的 MCP 服务、技能都带进来，
        // 而且 MCP 工具不受 --tools 白名单限制，必须从源头关掉
        foreach (string harness in new[] { "CLAUDE", "CURSOR" })
            foreach (string part in new[] { "SKILLS", "RULES", "AGENTS", "MCPS", "HOOKS" })
                psi.Environment[$"GROK_{harness}_{part}_ENABLED"] = "0";
        psi.Environment["GROK_MEMORY"] = "0";
        psi.Environment["GROK_DISABLE_AUTOUPDATER"] = "1";
        psi.Environment.Remove("GROK_SANDBOX");
        return psi;
    }

    private static void Kill(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
