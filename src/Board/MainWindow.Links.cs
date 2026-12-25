using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CorkBoard;

/// <summary>
/// 图钉缠线交互：
/// - 鼠标按住任意卡片顶部图钉（或夹子）拖出像素红线，松手磁吸到另一张卡片上形成思维导图/思维链
/// - 悬停图钉或红线时高亮整条连通链路，淡化无关线条
/// - 双击红线编辑关系标签；右键红线换色、切换有向/无向、反转方向、剪断连线
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, LinkView> _linkViews = new();
    private bool _linking;
    private ILinkableNode? _linkSource;
    private ILinkableNode? _linkHoverTarget;
    private LinkDraftView? _linkDraft;
    private string? _highlightSeedNode;
    private string? _highlightLinkId;

    private IReadOnlyList<BoardLink> Links => BoardGraph.LinksOf(Data);

    private void AddLink(BoardLink link) => (Data.Links ??= new()).Add(link);

    private void RemoveLink(BoardLink link)
    {
        Data.Links?.Remove(link);
        if (Data.Links is { Count: 0 }) Data.Links = null;
    }

    private void InitLinks()
    {
        PreviewMouseMove += LinkMouseMove;
        PreviewMouseLeftButtonUp += LinkMouseUp;
        PreviewMouseRightButtonDown += (_, e) =>
        {
            if (!_linking) return;
            e.Handled = true;
            CancelLinking(L.T("线收回去了"));
        };
        PreviewKeyDown += (_, e) =>
        {
            if (!_linking || e.Key != Key.Escape) return;
            e.Handled = true;
            CancelLinking(L.T("线收回去了"));
        };
    }

    // ---------- 节点注册 ----------

    private IEnumerable<ILinkableNode> AllLinkableNodes() =>
        BoardCanvas.Children.OfType<ILinkableNode>();

    private ILinkableNode? LinkableNodeOf(string id) =>
        AllLinkableNodes().FirstOrDefault(n => n.NodeId == id);

    private void BindNodeLinks(ILinkableNode node, FrameworkElement view)
    {
        var pin = node.PinHandle;
        pin.Cursor = Cursors.Cross;
        pin.ToolTip = L.T("拖到另一个图钉上连线");

        pin.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Overlay.Visibility == Visibility.Visible || _pulling || _linking) return;
            e.Handled = true;
            StartLinking(node, e.GetPosition(BoardCanvas));
        };
        pin.MouseEnter += (_, _) =>
        {
            if (_linking) return;
            node.SetLinkHighlight(target: true, inChain: false);
            HighlightChainFromNode(node.NodeId);
        };
        pin.MouseLeave += (_, _) =>
        {
            if (_linking) return;
            node.SetLinkHighlight(target: false, inChain: false);
            ClearChainHighlight();
        };

        // 卡片尺寸变化（例如编辑便签、添加清单条目、缩放图片）时更新连接线端点
        view.SizeChanged += (_, _) => PositionLinks();

        // 在节点右键菜单里按需插入图钉连线相关项
        if (view.ContextMenu is { } menu)
        {
            menu.Opened += (_, _) => PopulateNodeLinkMenu(node, menu);
        }
    }

    private void PopulateNodeLinkMenu(ILinkableNode node, ContextMenu menu)
    {
        foreach (var old in menu.Items.OfType<MenuItem>().Where(m => Equals(m.Tag, "link")).ToList())
            menu.Items.Remove(old);
        foreach (var sep in menu.Items.OfType<Separator>().Where(s => Equals(s.Tag, "link")).ToList())
            menu.Items.Remove(sep);

        var mine = Links.Where(l => l.From == node.NodeId || l.To == node.NodeId).ToList();
        if (mine.Count == 0) return;

        var sepItem = new Separator { Tag = "link" };
        menu.Items.Insert(0, sepItem);

        // 如果是便签且连成了思维链，提供直接交给 AI 整理整条链的快捷入口
        if (node is NoteView nv)
        {
            var chainNodes = BoardGraph.ConnectedComponent(Data, nv.Note.Id);
            var chainInbox = Data.Inbox.Where(n => chainNodes.Contains(n.Id)).ToList();
            if (chainInbox.Count >= 1)
            {
                var organizeChain = MenuEntry(
                    L.T($"整理这条思维链（{chainInbox.Count} 张便签）"),
                    "NodeOrganizeChain",
                    () => StartOrganizeChain(chainInbox));
                organizeChain.Tag = "link";
                menu.Items.Insert(0, organizeChain);
            }
        }

        var copyMd = MenuEntry(L.T("复制思维链（AI Markdown）"), "NodeCopyChainMd", () =>
        {
            var chain = BoardGraph.ConnectedComponent(Data, node.NodeId);
            CopyToClipboard(BoardGraph.ExportMarkdown(Data, _store.Current.Name, chain), L.T("已复制这条思维链（Markdown）"));
        });
        copyMd.Tag = "link";
        menu.Items.Insert(0, copyMd);

        var cut = MenuEntry(
            mine.Count > 1 ? L.T($"剪断连线（{mine.Count} 根）") : L.T("剪断连线"),
            "NodeCutLinks",
            () => CutLinksWithUndo(mine));
        cut.Tag = "link";
        menu.Items.Insert(0, cut);
    }

    // ---------- 拉线 ----------

    private void StartLinking(ILinkableNode source, Point mouseWorld)
    {
        _linking = true;
        _linkSource = source;
        _linkHoverTarget = null;
        source.SetLinkHighlight(target: true, inChain: true);

        _linkDraft = new LinkDraftView();
        LinkLayer.Children.Add(_linkDraft);
        _linkDraft.Update(source.PinAnchorIn(BoardCanvas), mouseWorld, snapped: false);
        Mouse.OverrideCursor = Cursors.Cross;
        Toast(L.T("拖到另一个图钉或卡片上松手（右键/Esc 取消）"));
    }

    private void LinkMouseMove(object sender, MouseEventArgs e)
    {
        if (!_linking || _linkSource is null || _linkDraft is null) return;
        if (e.LeftButton == MouseButtonState.Released)
        {
            CancelLinking(null);
            return;
        }
        var world = e.GetPosition(BoardCanvas);
        var target = LinkTargetAt(world, _linkSource.NodeId);

        if (target != _linkHoverTarget)
        {
            _linkHoverTarget?.SetLinkHighlight(target: false, inChain: false);
            _linkHoverTarget = target;
            _linkHoverTarget?.SetLinkHighlight(target: true, inChain: false);
        }

        var from = _linkSource.PinAnchorIn(BoardCanvas);
        var to = target is not null ? target.PinAnchorIn(BoardCanvas) : world;
        _linkDraft.Update(from, to, snapped: target is not null);
    }

    private void LinkMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_linking || _linkSource is null) return;
        e.Handled = true;

        var source = _linkSource;
        var world = e.GetPosition(BoardCanvas);
        var target = _linkHoverTarget ?? LinkTargetAt(world, source.NodeId);
        EndLinking();

        if (target is null) return;

        // 防止重复添加完全相同的同向连线
        if (Links.Any(l => l.From == source.NodeId && l.To == target.NodeId))
        {
            Toast(L.T("这两枚图钉之间已经连着了"));
            return;
        }

        var link = new BoardLink { From = source.NodeId, To = target.NodeId, Color = "red", Directed = true };
        AddLink(link);
        AddLinkView(link);
        PositionLinks();
        Save();
        Toast(L.T("连好了，双击红线写标签，右键换色或剪断"), () =>
        {
            RemoveLink(link);
            Save();
            BuildLinks();
            Toast(L.T("已撤销连线"));
        });
    }

    private void CancelLinking(string? message)
    {
        if (!_linking) return;
        EndLinking();
        if (message is not null) Toast(message);
    }

    private void EndLinking()
    {
        _linking = false;
        _linkSource?.SetLinkHighlight(target: false, inChain: false);
        _linkHoverTarget?.SetLinkHighlight(target: false, inChain: false);
        _linkSource = null;
        _linkHoverTarget = null;
        if (_linkDraft is not null)
        {
            LinkLayer.Children.Remove(_linkDraft);
            _linkDraft = null;
        }
        Mouse.OverrideCursor = null;
        ClearChainHighlight();
    }

    private ILinkableNode? LinkTargetAt(Point world, string excludeId)
    {
        // 先优先吸附图钉周围（半径 28），再退回吸附卡片主体
        ILinkableNode? bestPin = null;
        double bestDist = 28;
        foreach (var node in AllLinkableNodes())
        {
            if (node.NodeId == excludeId) continue;
            double d = (node.PinAnchorIn(BoardCanvas) - world).Length;
            if (d < bestDist)
            {
                bestDist = d;
                bestPin = node;
            }
        }
        if (bestPin is not null) return bestPin;

        return BoardCanvas.Children.OfType<FrameworkElement>()
            .OfType<ILinkableNode>()
            .Where(n => n.NodeId != excludeId)
            .Select(n => (Node: n, View: (FrameworkElement)n))
            .Where(pair =>
            {
                var r = RectOf(pair.View);
                r.Inflate(6, 6);
                return r.Contains(world);
            })
            .OrderByDescending(pair => Panel.GetZIndex(pair.View))
            .Select(pair => pair.Node)
            .FirstOrDefault();
    }

    // ---------- 渲染与定位 ----------

    private void BuildLinks()
    {
        _linkViews.Clear();
        LinkLayer.Children.Clear();
        if (_linkDraft is not null) LinkLayer.Children.Add(_linkDraft);

        // 收进抽屉的清单连线先留着：放回板上时还能自动接回来
        var keep = BoardGraph.AliveNodeIds(Data);
        foreach (var s in Data.Drawer ?? new()) keep.Add(s.Id);
        foreach (var dead in Links.Where(l => !keep.Contains(l.From) || !keep.Contains(l.To)).ToList())
            RemoveLink(dead);

        var onBoard = BoardGraph.AliveNodeIds(Data);
        foreach (var link in Links.Where(l => onBoard.Contains(l.From) && onBoard.Contains(l.To)))
            AddLinkView(link);

        PositionLinks();
        ApplyChainHighlight();
    }

    private LinkView AddLinkView(BoardLink link)
    {
        var view = new LinkView(link);
        view.HoverChanged += v =>
        {
            if (_linking) return;
            if (v.IsHovered)
            {
                _highlightLinkId = v.Model.Id;
                _highlightSeedNode = v.Model.From;
            }
            else if (_highlightLinkId == v.Model.Id)
            {
                _highlightLinkId = null;
                _highlightSeedNode = null;
            }
            ApplyChainHighlight();
        };
        view.DoubleClicked += v => BeginEditLinkLabel(v.Model);
        view.MenuOpening += (v, menu) => PopulateLinkMenu(v, menu);

        LinkLayer.Children.Insert(0, view);
        _linkViews[link.Id] = view;
        return view;
    }

    private void PositionLinks()
    {
        if (_linkViews.Count == 0) return;
        foreach (var link in Links)
        {
            if (!_linkViews.TryGetValue(link.Id, out var view)) continue;
            var a = LinkableNodeOf(link.From);
            var b = LinkableNodeOf(link.To);
            if (a is null || b is null) continue;
            view.SetEndpoints(a.PinAnchorIn(BoardCanvas), b.PinAnchorIn(BoardCanvas));
        }
    }

    private void HighlightChainFromNode(string nodeId)
    {
        _highlightSeedNode = nodeId;
        _highlightLinkId = null;
        ApplyChainHighlight();
    }

    private void ClearChainHighlight()
    {
        _highlightSeedNode = null;
        _highlightLinkId = null;
        ApplyChainHighlight();
    }

    private void ApplyChainHighlight()
    {
        if (_highlightSeedNode is null && _highlightLinkId is null)
        {
            foreach (var v in _linkViews.Values) v.SetHighlight(active: false, dimmed: false);
            return;
        }
        var chainIds = _highlightSeedNode is not null
            ? BoardGraph.ChainLinkIds(Data, _highlightSeedNode)
            : new HashSet<string>();
        if (_highlightLinkId is not null) chainIds.Add(_highlightLinkId);

        if (chainIds.Count == 0)
        {
            foreach (var v in _linkViews.Values) v.SetHighlight(active: false, dimmed: false);
            return;
        }

        foreach (var (id, v) in _linkViews)
        {
            bool hit = chainIds.Contains(id);
            v.SetHighlight(active: hit, dimmed: !hit);
        }
    }

    // ---------- 连线编辑与菜单 ----------

    private void PopulateLinkMenu(LinkView view, ContextMenu menu)
    {
        var link = view.Model;
        menu.Items.Clear();

        menu.Items.Add(MenuEntry(L.T("编辑关系标签…"), "LinkEditLabel", () => BeginEditLinkLabel(link)));
        menu.Items.Add(new Separator());

        var colorMenu = new MenuItem { Style = Ui.Style("PixelMenuItem"), Header = L.T("换线色") };
        foreach (var c in BoardGraph.Palette)
        {
            string key = c.Key;
            string prefix = link.Color == key ? "✓ " : "  ";
            var item = MenuEntry(prefix + L.T(c.Label), $"LinkColor_{key}", () =>
            {
                link.Color = key;
                view.SetEndpoints(
                    LinkableNodeOf(link.From)?.PinAnchorIn(BoardCanvas) ?? default,
                    LinkableNodeOf(link.To)?.PinAnchorIn(BoardCanvas) ?? default);
                Save();
            });
            colorMenu.Items.Add(item);
        }
        menu.Items.Add(colorMenu);

        menu.Items.Add(MenuEntry(
            link.Directed ? L.T("改为无向连线") : L.T("改为有向箭头"),
            "LinkToggleDir",
            () =>
            {
                link.Directed = !link.Directed;
                PositionLinks();
                Save();
            }));

        if (link.Directed)
        {
            menu.Items.Add(MenuEntry(L.T("反转箭头方向"), "LinkReverse", () =>
            {
                (link.From, link.To) = (link.To, link.From);
                PositionLinks();
                Save();
            }));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("剪断这根线"), "LinkCut", () => CutLinksWithUndo(new[] { link })));
    }

    private void BeginEditLinkLabel(BoardLink link)
    {
        var body = new StackPanel();
        body.Children.Add(Heading(L.T("连线关系标签")));
        body.Children.Add(Label(L.T("写一两个词描述这两张的关系，例如：导致、下一步、参考、分支（留空清除）")));
        var box = Ui.Input(link.Label);
        box.AcceptsReturn = false;
        body.Children.Add(Ui.InputField(box));

        void SaveLabel()
        {
            link.Label = box.Text.Trim();
            CloseOverlay();
            if (_linkViews.TryGetValue(link.Id, out var view)) view.RefreshLabel();
            Save();
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { SaveLabel(); e.Handled = true; }
        };
        body.Children.Add(ButtonRow(
            Ui.Btn(L.T("取消"), CloseOverlay, id: "LinkLabelCancel"),
            Ui.Btn(L.T("保存"), SaveLabel, Accent, "LinkLabelSave")));
        ShowOverlay(body, 460, CloseOverlay);
        FocusWhenShown(box, selectAll: true);
    }

    private void CutLinksWithUndo(IReadOnlyList<BoardLink> targets)
    {
        var removed = targets.ToList();
        if (removed.Count == 0) return;
        foreach (var l in removed) RemoveLink(l);
        Save();
        BuildLinks();
        Toast(removed.Count == 1 ? L.T("剪断了一根线") : L.T($"剪断了 {removed.Count} 根线"), () =>
        {
            RestoreLinks(removed);
            Save();
            BuildLinks();
            Toast(L.T("恢复了"));
        });
    }

    private List<BoardLink> RemoveLinksForNode(string nodeId)
    {
        var removed = Links.Where(l => l.From == nodeId || l.To == nodeId).ToList();
        foreach (var l in removed) RemoveLink(l);
        return removed;
    }

    private void RestoreLinks(IEnumerable<BoardLink> links)
    {
        var keep = BoardGraph.AliveNodeIds(Data);
        foreach (var s in Data.Drawer ?? new()) keep.Add(s.Id);
        foreach (var l in links)
        {
            if (!keep.Contains(l.From) || !keep.Contains(l.To)) continue;
            if (Links.Any(x => x.Id == l.Id)) continue;
            AddLink(l);
        }
    }

    /// <summary>便签或相片拖进夹子时，把连在它们身上的线平滑转移到夹子上，避免关系丢失。</summary>
    private void RedirectNodeLinks(string oldId, string newId)
    {
        if (Data.Links is null) return;
        foreach (var l in Data.Links.ToList())
        {
            if (l.From == oldId) l.From = newId;
            if (l.To == oldId) l.To = newId;
            // 移除自环
            if (l.From == l.To) { RemoveLink(l); continue; }
            // 去重
            if (Links.Any(x => x != l && x.From == l.From && x.To == l.To))
                RemoveLink(l);
        }
    }

    private void CopyToClipboard(string text, string okMessage)
    {
        try
        {
            Clipboard.SetText(text);
            Toast(okMessage);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Toast(L.T("剪贴板被占用，请再试一次"));
        }
    }
}
