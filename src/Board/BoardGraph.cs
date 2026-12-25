using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace CorkBoard;

/// <summary>图钉连线的调色板项。</summary>
public sealed record ThreadColor(string Key, string Label, Color Line, Color Highlight, Color Shadow);

/// <summary>板面上一个可被连线的语义节点（供拓扑分析与 AI 导出使用）。</summary>
public sealed record BoardNodeInfo(
    string Id,
    string Kind,
    string Title,
    string Detail,
    string Status,
    bool InSource);

/// <summary>提取后的子图结构，可直接喂给 AI 提示词或导出。</summary>
public sealed class BoardGraphSummary
{
    public List<BoardNodeInfo> Nodes { get; set; } = new();
    public List<BoardLink> Links { get; set; } = new();
    public List<string> Chains { get; set; } = new();
    public List<string> RootIds { get; set; } = new();
    public List<List<string>> Components { get; set; } = new();
    public bool HasCycle { get; set; }
}

/// <summary>
/// 思维导图 / 思维链图结构工具：
/// 负责节点索引、连通分量、根→叶思维链路径提取、环路检测，以及给 AI / 外部脚本用的 Markdown 与 JSON 导出。
/// </summary>
public static class BoardGraph
{
    public static readonly ThreadColor[] Palette =
    {
        new("red",    "红", Color.FromRgb(0xC8, 0x3E, 0x32), Color.FromRgb(0xF0, 0x7A, 0x6A), Color.FromArgb(0x68, 0x24, 0x0A, 0x06)),
        new("blue",   "蓝", Color.FromRgb(0x3D, 0x7F, 0xB8), Color.FromRgb(0x88, 0xC4, 0xF0), Color.FromArgb(0x68, 0x0C, 0x1E, 0x30)),
        new("yellow", "黄", Color.FromRgb(0xD9, 0xA2, 0x1E), Color.FromRgb(0xFF, 0xE0, 0x78), Color.FromArgb(0x68, 0x38, 0x24, 0x04)),
        new("green",  "绿", Color.FromRgb(0x3F, 0x8A, 0x42), Color.FromRgb(0x8A, 0xD4, 0x88), Color.FromArgb(0x68, 0x0E, 0x24, 0x10)),
        new("ink",    "墨", Color.FromRgb(0x3B, 0x2A, 0x16), Color.FromRgb(0x8A, 0x70, 0x52), Color.FromArgb(0x60, 0x18, 0x10, 0x08)),
    };

    public static ThreadColor ColorOf(string? key) =>
        Palette.FirstOrDefault(c => c.Key == key) ?? Palette[0];

    public static string NormalizeColor(string? key) =>
        Palette.Any(c => c.Key == key) ? key! : "red";

    public static IReadOnlyList<BoardLink> LinksOf(BoardData board) =>
        (IReadOnlyList<BoardLink>?)board.Links ?? Array.Empty<BoardLink>();

    /// <summary>收集当前板面上所有活着的节点 ID。</summary>
    public static HashSet<string> AliveNodeIds(BoardData board)
    {
        var ids = new HashSet<string>();
        foreach (var n in board.Inbox) ids.Add(n.Id);
        foreach (var s in board.Sheets) ids.Add(s.Id);
        foreach (var c in board.Clips) ids.Add(c.Id);
        foreach (var p in board.Photos ?? new()) ids.Add(p.Id);
        return ids;
    }

    /// <summary>把板上所有可连线对象转换成精简语义节点。</summary>
    public static Dictionary<string, BoardNodeInfo> ResolveNodes(BoardData board, IReadOnlySet<string>? sourceIds = null)
    {
        var map = new Dictionary<string, BoardNodeInfo>();
        foreach (var n in board.Inbox)
        {
            string title = OneLine(n.Text, 64);
            map[n.Id] = new BoardNodeInfo(n.Id, "note", title, n.Text, "inbox", sourceIds?.Contains(n.Id) == true);
        }
        foreach (var s in board.Sheets)
        {
            int done = s.Items.Count(i => i.State != ItemState.Open);
            string status = s.AllDone() ? "done" : $"{done}/{s.Items.Count}";
            string detail = string.Join("\n", s.Items.Select(i => $"- [{(i.State == ItemState.Done ? "x" : i.State == ItemState.Struck ? "-" : " ")}] {i.Text}"));
            map[s.Id] = new BoardNodeInfo(s.Id, $"sheet:{s.Kind}", OneLine(s.Title, 48), detail, status, sourceIds?.Contains(s.Id) == true);
        }
        foreach (var c in board.Clips)
        {
            string detail = string.Join("\n", c.Notes.Take(8).Select(n => $"- {OneLine(n.Text, 60)}"));
            map[c.Id] = new BoardNodeInfo(c.Id, "clip", OneLine(c.Title, 48), detail, $"{c.Notes.Count} notes", sourceIds?.Contains(c.Id) == true);
        }
        foreach (var p in board.Photos ?? new())
        {
            string title = string.IsNullOrWhiteSpace(p.Caption) ? "（无说明图片）" : OneLine(p.Caption, 48);
            map[p.Id] = new BoardNodeInfo(p.Id, "photo", title, p.Caption, "photo", sourceIds?.Contains(p.Id) == true);
        }
        return map;
    }

    /// <summary>获取与指定节点相连的整条无向连通分量（含自己）。</summary>
    public static HashSet<string> ConnectedComponent(BoardData board, string startId)
    {
        var links = LinksOf(board);
        var alive = AliveNodeIds(board);
        var group = new HashSet<string>();
        if (!alive.Contains(startId)) return group;

        var queue = new Queue<string>();
        group.Add(startId);
        queue.Enqueue(startId);
        while (queue.Count > 0)
        {
            string cur = queue.Dequeue();
            foreach (var l in links)
            {
                string? next = l.From == cur ? l.To : l.To == cur ? l.From : null;
                if (next is not null && alive.Contains(next) && group.Add(next))
                    queue.Enqueue(next);
            }
        }
        return group;
    }

    /// <summary>查找从某节点出发的所有关联连线（可选区分上下游）。</summary>
    public static HashSet<string> ChainLinkIds(BoardData board, string seedNodeId)
    {
        var nodes = ConnectedComponent(board, seedNodeId);
        return LinksOf(board)
            .Where(l => nodes.Contains(l.From) && nodes.Contains(l.To))
            .Select(l => l.Id)
            .ToHashSet();
    }

    /// <summary>分析指定便签集合关联的图结构（包括与板上清单/夹子/图片之间的一跳邻边）。</summary>
    public static BoardGraphSummary Analyze(BoardData board, IReadOnlyList<Note> source, bool includeNeighbors = true)
    {
        var sourceIds = source.Select(n => n.Id).ToHashSet();
        var allNodes = ResolveNodes(board, sourceIds);
        var allLinks = LinksOf(board).Where(l => allNodes.ContainsKey(l.From) && allNodes.ContainsKey(l.To)).ToList();

        var relevantLinks = allLinks.Where(l =>
            includeNeighbors
                ? sourceIds.Contains(l.From) || sourceIds.Contains(l.To)
                : sourceIds.Contains(l.From) && sourceIds.Contains(l.To)).ToList();

        var relevantNodeIds = new HashSet<string>(sourceIds);
        foreach (var l in relevantLinks)
        {
            relevantNodeIds.Add(l.From);
            relevantNodeIds.Add(l.To);
        }
        // 也纳入子图节点之间的连线（例如两个邻近的外部节点之间已有关系）
        if (includeNeighbors && relevantNodeIds.Count > sourceIds.Count)
        {
            relevantLinks = allLinks
                .Where(l => relevantNodeIds.Contains(l.From) && relevantNodeIds.Contains(l.To))
                .ToList();
        }

        // 把夹子内部待整理的便签也纳入节点映射（如果 source 来自夹子）
        foreach (var n in source)
        {
            if (!allNodes.ContainsKey(n.Id))
                allNodes[n.Id] = new BoardNodeInfo(n.Id, "note", OneLine(n.Text, 64), n.Text, "clip-note", true);
        }

        return BuildSummary(
            relevantNodeIds.Where(allNodes.ContainsKey).Select(id => allNodes[id]).ToList(),
            relevantLinks);
    }

    /// <summary>分析整块木板（或指定节点子集）。</summary>
    public static BoardGraphSummary AnalyzeBoard(BoardData board, IReadOnlySet<string>? subset = null)
    {
        var allNodes = ResolveNodes(board, subset);
        var nodes = subset is null
            ? allNodes.Values.ToList()
            : allNodes.Values.Where(n => subset.Contains(n.Id)).ToList();
        var nodeSet = nodes.Select(n => n.Id).ToHashSet();
        var links = LinksOf(board).Where(l => nodeSet.Contains(l.From) && nodeSet.Contains(l.To)).ToList();
        return BuildSummary(nodes, links);
    }

    private static BoardGraphSummary BuildSummary(List<BoardNodeInfo> nodes, List<BoardLink> links)
    {
        var summary = new BoardGraphSummary { Nodes = nodes, Links = links };
        if (links.Count == 0) return summary;

        var byId = nodes.ToDictionary(n => n.Id);
        var outAdj = new Dictionary<string, List<BoardLink>>();
        var inDeg = new Dictionary<string, int>();
        var undirected = new Dictionary<string, HashSet<string>>();

        foreach (var n in nodes)
        {
            outAdj[n.Id] = new List<BoardLink>();
            inDeg[n.Id] = 0;
            undirected[n.Id] = new HashSet<string>();
        }
        foreach (var l in links)
        {
            undirected[l.From].Add(l.To);
            undirected[l.To].Add(l.From);
            if (l.Directed)
            {
                outAdj[l.From].Add(l);
                inDeg[l.To]++;
            }
            else
            {
                outAdj[l.From].Add(l);
            }
        }

        // 连通分量（仅记录有连线的组件，孤立节点单独看）
        var seenComp = new HashSet<string>();
        foreach (var n in nodes.Where(x => undirected[x.Id].Count > 0))
        {
            if (!seenComp.Add(n.Id)) continue;
            var comp = new List<string>();
            var q = new Queue<string>();
            q.Enqueue(n.Id);
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                comp.Add(cur);
                foreach (var next in undirected[cur])
                    if (seenComp.Add(next)) q.Enqueue(next);
            }
            summary.Components.Add(comp);
        }

        // 环路检测（只检查有向边）
        var state = new Dictionary<string, int>(); // 0 未访, 1 访问中, 2 完成
        bool HasCycleDfs(string id)
        {
            state[id] = 1;
            foreach (var l in outAdj[id].Where(e => e.Directed))
            {
                int s = state.GetValueOrDefault(l.To);
                if (s == 1) return true;
                if (s == 0 && HasCycleDfs(l.To)) return true;
            }
            state[id] = 2;
            return false;
        }
        foreach (var n in nodes)
        {
            if (state.GetValueOrDefault(n.Id) == 0 && HasCycleDfs(n.Id))
            {
                summary.HasCycle = true;
                break;
            }
        }

        // 识别根节点（入度为 0 且有出边；若组件全是环则取该组件第一个节点）
        var connectedIds = nodes.Where(n => undirected[n.Id].Count > 0).Select(n => n.Id).ToHashSet();
        summary.RootIds = connectedIds
            .Where(id => inDeg[id] == 0 && outAdj[id].Count > 0)
            .ToList();
        foreach (var comp in summary.Components)
        {
            if (!comp.Any(id => summary.RootIds.Contains(id)))
                summary.RootIds.Add(comp[0]);
        }

        // 提取从根出发的思维链路径（最多 40 条，防指数爆炸）
        string NodeTag(string id)
        {
            var n = byId[id];
            string shortTitle = OneLine(n.Title, 24);
            return $"[{id}:{shortTitle}]";
        }

        void Walk(string cur, string path, HashSet<string> visited, int depth)
        {
            if (summary.Chains.Count >= 40 || depth >= 10)
            {
                summary.Chains.Add(path + " …");
                return;
            }
            var edges = outAdj[cur].Where(e => !visited.Contains(e.To)).ToList();
            if (edges.Count == 0)
            {
                if (depth > 0) summary.Chains.Add(path);
                return;
            }
            foreach (var e in edges)
            {
                string arrow = e.Directed
                    ? (string.IsNullOrWhiteSpace(e.Label) ? " -> " : $" -({e.Label.Trim()})-> ")
                    : (string.IsNullOrWhiteSpace(e.Label) ? " -- " : $" -({e.Label.Trim()})-- ");
                visited.Add(e.To);
                Walk(e.To, path + arrow + NodeTag(e.To), visited, depth + 1);
                visited.Remove(e.To);
                if (summary.Chains.Count >= 40) return;
            }
        }

        foreach (var root in summary.RootIds)
        {
            var visited = new HashSet<string> { root };
            Walk(root, NodeTag(root), visited, 0);
            if (summary.Chains.Count >= 40) break;
        }

        // 兜底：若存在无向孤立边没被根→叶遍历覆盖，补列出来
        if (summary.Chains.Count == 0)
        {
            foreach (var l in links.Take(40))
            {
                string arrow = l.Directed ? " -> " : " -- ";
                string edge = string.IsNullOrWhiteSpace(l.Label) ? arrow : $" -({l.Label.Trim()}){(l.Directed ? "->" : "--")} ";
                summary.Chains.Add(NodeTag(l.From) + edge + NodeTag(l.To));
            }
        }

        return summary;
    }

    /// <summary>导出为方便粘贴给 AI 的 Markdown（含思维链路径、Mermaid 图与节点清单）。</summary>
    public static string ExportMarkdown(BoardData board, string boardName, IReadOnlySet<string>? subset = null)
    {
        var g = AnalyzeBoard(board, subset);
        var sb = new StringBuilder();
        sb.AppendLine($"# {boardName}（思维导图与思维链）");
        sb.AppendLine();
        sb.AppendLine($"- 节点数：{g.Nodes.Count}");
        sb.AppendLine($"- 连线数：{g.Links.Count}");
        if (g.HasCycle) sb.AppendLine("- 提示：图中包含环路/双向循环引用");
        sb.AppendLine();

        if (g.Chains.Count > 0)
        {
            sb.AppendLine("## 思维链路径");
            foreach (var chain in g.Chains)
                sb.AppendLine($"- {chain}");
            sb.AppendLine();
        }

        if (g.Links.Count > 0)
        {
            sb.AppendLine("## 拓扑图（Mermaid）");
            sb.AppendLine("```mermaid");
            sb.AppendLine("flowchart LR");
            foreach (var n in g.Nodes.Where(n => g.Links.Any(l => l.From == n.Id || l.To == n.Id)))
            {
                string label = MermaidEscape(OneLine(n.Title, 32));
                sb.AppendLine($"  n_{n.Id}[\"{label}\"]");
            }
            foreach (var l in g.Links)
            {
                string arrow = l.Directed ? "-->" : "---";
                string text = string.IsNullOrWhiteSpace(l.Label) ? "" : $"|\"{MermaidEscape(l.Label.Trim())}\"|";
                sb.AppendLine($"  n_{l.From} {arrow}{text} n_{l.To}");
            }
            sb.AppendLine("```");
            sb.AppendLine();
        }

        sb.AppendLine("## 节点详情");
        foreach (var n in g.Nodes)
        {
            sb.AppendLine($"### [{n.Id}] {n.Title} ({n.Kind} · {n.Status})");
            if (!string.IsNullOrWhiteSpace(n.Detail) && n.Detail.Trim() != n.Title.Trim())
                sb.AppendLine(n.Detail.Trim());
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>导出为结构化精简 JSON（去掉坐标噪音，方便外部脚本/Agent 消费）。</summary>
    public static string ExportJson(BoardData board, string boardName, IReadOnlySet<string>? subset = null)
    {
        var g = AnalyzeBoard(board, subset);
        var payload = new
        {
            board = boardName,
            has_cycle = g.HasCycle,
            chains = g.Chains,
            nodes = g.Nodes.Select(n => new
            {
                id = n.Id,
                kind = n.Kind,
                title = n.Title,
                detail = n.Detail,
                status = n.Status,
            }),
            links = g.Links.Select(l => new
            {
                id = l.Id,
                from = l.From,
                to = l.To,
                label = l.Label,
                color = l.Color,
                directed = l.Directed,
            }),
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        });
    }

    public static string OneLine(string text, int max)
    {
        string flat = string.Join(" ", text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    private static string MermaidEscape(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "'").Replace("\r", " ").Replace("\n", " ");
}
