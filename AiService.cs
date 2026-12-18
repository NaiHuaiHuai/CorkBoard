using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CorkBoard;

/// <summary>整理失败的原因。NotLoggedIn 和 NeedsSetup 决定错误页上出现哪个按钮。</summary>
public sealed class AiException(string message, bool notLoggedIn = false, bool needsSetup = false) : Exception(message)
{
    public bool NotLoggedIn { get; } = notLoggedIn;
    public bool NeedsSetup { get; } = needsSetup;
}

/// <summary>一家 AI 服务。除本机 Claude Code 外都走 OpenAI 兼容接口。</summary>
public sealed record AiProvider(string Id, string Name, string BaseUrl, string DefaultModel, string KeyUrl, int? MaxTokens = null)
{
    public bool IsClaudeCode => Id == AiProviders.ClaudeCodeId;
    public bool IsCustom => Id == AiProviders.CustomId;
    /// <summary>自定义服务可能是本地模型（如 Ollama），不一定需要 Key。</summary>
    public bool RequiresKey => !IsClaudeCode && !IsCustom;
}

public static class AiProviders
{
    public const string ClaudeCodeId = "claude-code";
    public const string CustomId = "custom";

    public static readonly IReadOnlyList<AiProvider> All = new[]
    {
        new AiProvider(ClaudeCodeId, "Claude", "", "", ""),
        new AiProvider("chatgpt", "ChatGPT", "https://api.openai.com/v1", "gpt-6-luna", "https://platform.openai.com/api-keys"),
        new AiProvider("gemini", "Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.8-flash", "https://aistudio.google.com/apikey"),
        new AiProvider("grok", "Grok", "https://api.x.ai/v1", "grok-4.7", "https://console.x.ai"),
        // DeepSeek 文档建议显式给足 max_tokens，否则 JSON 可能被截断
        new AiProvider("deepseek", "DeepSeek", "https://api.deepseek.com", "deepseek-flash", "https://platform.deepseek.com/api_keys", MaxTokens: 8192),
        new AiProvider(CustomId, L.T("自定义 AI"), "", "", ""),
    };

    public static AiProvider Get(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];
}

/// <summary>
/// API Key 用 Windows DPAPI 加密后单独存放，只有当前 Windows 用户能解开。
/// 不放进 board.json，这样分享或备份便签数据时不会带上 Key。
/// </summary>
public sealed class KeyStore(string dir)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CorkBoard.ApiKeys.v1");
    private string FilePath => Path.Combine(dir, "keys.dat");

    private Dictionary<string, string> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (JsonException) { return new(); }
    }

    public string? Get(string id)
    {
        if (!Load().TryGetValue(id, out string? stored)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null; // 换了 Windows 账号或电脑后解不开，当作没填
        }
    }

    public void Set(string id, string? key)
    {
        var all = Load();
        if (string.IsNullOrEmpty(key)) all.Remove(id);
        else all[id] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy, DataProtectionScope.CurrentUser));

        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(all));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>界面上只显示尾号，方便确认填的是哪个。</summary>
    public string? Tail(string id)
    {
        string? key = Get(id);
        return key is null ? null : key.Length <= 4 ? "****" : key[^4..];
    }
}

/// <summary>OpenAI 兼容接口的调用。只发提示词、不开放任何工具。</summary>
public static class OpenAiClient
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(5);

    public static async Task<string> ChatAsync(string name, string baseUrl, string? key, string model, string prompt, int? maxTokens, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(RequestTimeout);

        // 大多数服务支持强制 JSON；不支持的会报 400，那就去掉再试一次，靠提示词和解析兜底
        var (status, body) = await PostAsync(name, baseUrl, key, Payload(model, prompt, maxTokens, json: true), cancel, timeout.Token);
        if (status == HttpStatusCode.BadRequest && !IsModelProblem(body) && !IsKeyProblem(body))
            (status, body) = await PostAsync(name, baseUrl, key, Payload(model, prompt, maxTokens, json: false), cancel, timeout.Token);
        if (status != HttpStatusCode.OK) throw HttpError(name, status, body, key);

        return ReadContent(name, body);
    }

    public static async Task<List<string>> ListModelsAsync(string name, string baseUrl, string? key, CancellationToken cancel)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Endpoint(baseUrl, "models", key));
        Authorize(request, key);
        var (status, body) = await SendAsync(name, request, cancel, cancel);
        if (status != HttpStatusCode.OK) throw HttpError(name, status, body, key);

        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.GetProperty("data").EnumerateArray()
                .Select(m => m.GetProperty("id").GetString() ?? "")
                .Where(id => id.Length > 0)
                .Select(id => id.StartsWith("models/", StringComparison.Ordinal) ? id["models/".Length..] : id)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new AiException(L.T($"{name} 返回的模型列表看不懂，可以手动填模型名"));
        }
    }

    private static string Payload(string model, string prompt, int? maxTokens, bool json)
    {
        var body = new Dictionary<string, object> { ["model"] = model };
        body["messages"] = new[] { new { role = "user", content = prompt } };
        if (json) body["response_format"] = new { type = "json_object" };
        if (maxTokens is { } max) body["max_tokens"] = max;
        return JsonSerializer.Serialize(body);
    }

    private static async Task<(HttpStatusCode, string)> PostAsync(string name, string baseUrl, string? key, string payload, CancellationToken user, CancellationToken timeout)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint(baseUrl, "chat/completions", key))
        {
            Content = new StringContent(payload, new UTF8Encoding(false), "application/json"),
        };
        Authorize(request, key);
        return await SendAsync(name, request, user, timeout);
    }

    private static async Task<(HttpStatusCode, string)> SendAsync(string name, HttpRequestMessage request, CancellationToken user, CancellationToken timeout)
    {
        try
        {
            using (request)
            using (var response = await Http.SendAsync(request, timeout))
                return (response.StatusCode, await response.Content.ReadAsStringAsync(timeout));
        }
        catch (OperationCanceledException) when (user.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            throw new AiException(L.T($"{name} 超过 5 分钟没有返回，已停止"));
        }
        catch (HttpRequestException)
        {
            throw new AiException(L.T($"连不上 {name}。请检查网络；如果这项服务在你的网络下需要代理，请开启系统代理，或在 AI 设置里改接口地址。"), needsSetup: true);
        }
    }

    private static Uri Endpoint(string baseUrl, string path, string? key)
    {
        if (!Uri.TryCreate(baseUrl.Trim().TrimEnd('/') + "/" + path, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
            throw new AiException(L.T("接口地址不正确，应该以 https:// 开头"), needsSetup: true);
        // 明文 http 会把 Key 暴露在网络上，只允许本机地址（比如本地模型）
        if (uri.Scheme == "http" && !uri.IsLoopback && !string.IsNullOrEmpty(key))
            throw new AiException(L.T("为了保护 API Key，非本机地址必须使用 https://"), needsSetup: true);
        return uri;
    }

    private static void Authorize(HttpRequestMessage request, string? key)
    {
        if (!string.IsNullOrEmpty(key)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
    }

    private static string ReadContent(string name, string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var choice = doc.RootElement.GetProperty("choices")[0];
            string? content = choice.GetProperty("message").GetProperty("content").GetString();
            if (choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String && reason.GetString() == "length")
                throw new AiException(L.T($"{name} 的回答太长被截断了。可以少选几张便签再试，或者换个模型。"));
            if (string.IsNullOrWhiteSpace(content))
                throw new AiException(L.T($"{name} 返回了空内容，请再试一次"));
            return content;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new AiException(L.T($"{name} 返回的内容看不懂。如果用了中转服务，请确认它兼容 OpenAI 接口。"));
        }
    }

    private static bool IsModelProblem(string body) => ErrorMessage(body).Contains("model", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gemini 和 Grok 对无效 Key 返回 400，不是通常的 401，要看错误内容才能判断。</summary>
    private static bool IsKeyProblem(string body)
    {
        string message = ErrorMessage(body);
        return message.Contains("API key", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("API_KEY", StringComparison.OrdinalIgnoreCase);
    }

    private static AiException HttpError(string name, HttpStatusCode status, string body, string? key)
    {
        string detail = ErrorMessage(body);
        if (!string.IsNullOrEmpty(key)) detail = detail.Replace(key, "***");
        string tail = detail.Length > 0 ? L.T($"\n服务返回：{(detail.Length > 200 ? detail[..200] + "…" : detail)}") : "";
        if (status == HttpStatusCode.BadRequest && IsKeyProblem(body))
            status = HttpStatusCode.Unauthorized;
        return (int)status switch
        {
            401 => new AiException(L.T($"{name} 拒绝了这个 API Key，请检查是否填对。{tail}"), needsSetup: true),
            403 => new AiException(L.T($"{name} 拒绝访问。可能是账号没有权限，或者所在地区不支持。{tail}"), needsSetup: true),
            404 => new AiException(L.T($"{name} 找不到这个模型或接口，请检查模型名和接口地址。{tail}"), needsSetup: true),
            402 or 429 => new AiException(L.T($"{name} 提示额度不足或请求太频繁。API 额度通常和网页版会员是分开的，请到它的控制台确认。{tail}")),
            >= 500 => new AiException(L.T($"{name} 服务暂时出错（{(int)status}），请稍后再试。{tail}")),
            _ => new AiException(L.T($"{name} 返回错误（{(int)status}）。{tail}"), needsSetup: true),
        };
    }

    private static string ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) root = root[0]; // Gemini 有时返回数组
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.String) return error.GetString() ?? "";
                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message)) return message.GetString() ?? "";
            }
        }
        catch (JsonException) { /* 不是 JSON，比如网关的错误页 */ }
        return "";
    }
}

/// <summary>按当前选择把提示词交给对应的 AI，返回它输出的 JSON 文本。</summary>
public static class AiService
{
    public static AiProvider Current(BoardData data) => AiProviders.Get(data.AiProvider);

    /// <summary>当前服务的登录程序路径；不走账号登录时为空。</summary>
    public static string? LoginExe(BoardData data)
    {
        var provider = Current(data);
        if (provider.IsClaudeCode) return ClaudeRunner.Locate(data.ClaudePath);
        return UsesAccount(data, provider) ? AccountCli.Locate(provider.Id) : null;
    }

    /// <summary>打开登录窗口。Claude 和其他工具的登录命令不一样。</summary>
    public static void OpenLogin(BoardData data, string exe)
    {
        if (Current(data).IsClaudeCode) ClaudeRunner.OpenLogin(exe);
        else AccountCli.OpenLogin(exe);
    }

    public static string ModelOf(BoardData data, AiProvider provider) =>
        data.AiModels.TryGetValue(provider.Id, out string? model) && !string.IsNullOrWhiteSpace(model) ? model.Trim() : provider.DefaultModel;

    public static string BaseUrlOf(BoardData data, AiProvider provider) =>
        data.AiUrls.TryGetValue(provider.Id, out string? url) && !string.IsNullOrWhiteSpace(url) ? url.Trim() : provider.BaseUrl;

    /// <summary>账号登录和 API Key 的模型分开存：账号能用的模型通常和 API 不一样。</summary>
    private static string AccountModelKey(string id) => id + ":account";

    public static string AccountModelOf(BoardData data, AiProvider provider) =>
        data.AiModels.GetValueOrDefault(AccountModelKey(provider.Id), "").Trim();

    public static void SetAccountModel(BoardData data, AiProvider provider, string model)
    {
        model = model.Trim();
        if (model.Length == 0) data.AiModels.Remove(AccountModelKey(provider.Id));
        else data.AiModels[AccountModelKey(provider.Id)] = model;
    }

    /// <summary>用账号登录还是 API Key。没选过时，已装好命令行工具就默认用账号。</summary>
    public static bool UsesAccount(BoardData data, AiProvider provider)
    {
        if (!AccountCli.Supports(provider.Id)) return false;
        if (data.AiAuthModes.TryGetValue(provider.Id, out string? mode)) return mode == "account";
        return AccountCli.Locate(provider.Id) is not null;
    }

    /// <summary>这次用的是谁，显示在页面上，让用户清楚便签会发给哪里。</summary>
    public static string Describe(BoardData data)
    {
        var provider = Current(data);
        if (provider.IsClaudeCode) return L.T("本机 Claude Code");
        if (UsesAccount(data, provider))
        {
            string accountModel = AccountModelOf(data, provider);
            return accountModel.Length > 0 ? L.T($"{provider.Name} 账号（{accountModel}）") : L.T($"{provider.Name} 账号");
        }
        string model = ModelOf(data, provider);
        return model.Length > 0 ? L.T($"{provider.Name}（{model}）") : provider.Name;
    }

    /// <summary>发送前检查配置，缺什么就直接提示，不白等一次请求。</summary>
    public static (string BaseUrl, string? Key, string Model) RequireApiConfig(BoardData data, KeyStore keys, AiProvider provider)
    {
        string baseUrl = BaseUrlOf(data, provider), model = ModelOf(data, provider);
        string? key = keys.Get(provider.Id);
        if (provider.RequiresKey && string.IsNullOrEmpty(key))
            throw new AiException(L.T($"还没有填 {provider.Name} 的 API Key。"), needsSetup: true);
        if (baseUrl.Length == 0) throw new AiException(L.T("还没有填接口地址。"), needsSetup: true);
        if (model.Length == 0) throw new AiException(L.T("还没有填模型名。"), needsSetup: true);
        return (baseUrl, key, model);
    }

    public static async Task<string> RunAsync(BoardData data, KeyStore keys, string prompt, string schema, CancellationToken cancel)
    {
        var provider = Current(data);
        if (provider.IsClaudeCode)
        {
            string exe = ClaudeRunner.Locate(data.ClaudePath)
                ?? throw new AiException(L.T("没有找到 Claude Code。可以在 AI 设置里手动指定 claude.exe 的位置，或者换一个 AI。"), needsSetup: true);
            // 工作目录用空的临时目录，不用数据目录（那里有 board.json 和 keys.dat）
            string workDir = Path.Combine(Path.GetTempPath(), "corkboard-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workDir);
            try
            {
                return await ClaudeRunner.RunAsync(exe, prompt, schema, workDir, cancel);
            }
            finally
            {
                try { Directory.Delete(workDir, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 临时目录，删不掉也不影响 */ }
            }
        }

        if (UsesAccount(data, provider))
        {
            string exe = AccountCli.Locate(provider.Id)
                ?? throw new AiException(L.T($"没有找到 {AccountCli.ToolName(provider.Id)}。可以先安装它，或者在 AI 设置里改用 API Key。"), needsSetup: true);
            return await AccountCli.RunAsync(provider.Id, provider.Name, exe, AccountModelOf(data, provider), prompt, cancel);
        }

        var (baseUrl, key, model) = RequireApiConfig(data, keys, provider);
        return await OpenAiClient.ChatAsync(provider.Name, baseUrl, key, model, prompt, provider.MaxTokens, cancel);
    }

    /// <summary>发一条很短的消息，确认 Key、模型和地址都能用。</summary>
    public static Task<string> TestAsync(BoardData data, KeyStore keys, AiProvider provider, CancellationToken cancel)
    {
        if (UsesAccount(data, provider))
        {
            string exe = AccountCli.Locate(provider.Id)
                ?? throw new AiException(L.T($"没有找到 {AccountCli.ToolName(provider.Id)}。"), needsSetup: true);
            return AccountCli.RunAsync(provider.Id, provider.Name, exe, AccountModelOf(data, provider), "Reply with this JSON only: {\"ok\":true}", cancel);
        }

        var (baseUrl, key, model) = RequireApiConfig(data, keys, provider);
        return OpenAiClient.ChatAsync(provider.Name, baseUrl, key, model, "Reply with this JSON only: {\"ok\":true}", provider.MaxTokens, cancel);
    }

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
