#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
CorkBoard 思维导图 / 思维链读取与导出脚本（零第三方依赖）。

方便 Claude Code / Codex / 其他 AI Agent 或自动化脚本直接读取本机软木板的
节点与图钉红线结构，并输出精简语义 Markdown、Mermaid 图或 JSON。

用法示例：
  python tools/corkboard_graph.py summary
  python tools/corkboard_graph.py mermaid --board 工作
  python tools/corkboard_graph.py json --out board_graph.json
  python tools/corkboard_graph.py chains
"""

from __future__ import annotations

import argparse
import json
import os
import sys
from collections import deque
from pathlib import Path
from typing import Any


def default_data_dir() -> Path:
    custom = os.environ.get("CORKBOARD_DATA")
    if custom:
        return Path(custom)
    return Path.home() / ".corkboard"


def one_line(text: str, limit: int = 60) -> str:
    flat = " ".join(part.strip() for part in (text or "").splitlines() if part.strip())
    return flat if len(flat) <= limit else flat[:limit] + "…"


def mermaid_escape(text: str) -> str:
    return text.replace("\\", "\\\\").replace('"', "'").replace("\r", " ").replace("\n", " ")


def load_board(data_dir: Path, board_query: str | None) -> tuple[str, dict[str, Any]]:
    index_path = data_dir / "boards.json"
    boards: list[dict[str, Any]] = []
    current_id = "main"

    if index_path.exists():
        idx = json.loads(index_path.read_text(encoding="utf-8-sig"))
        boards = idx.get("Boards") or []
        current_id = idx.get("CurrentId") or "main"

    if not boards:
        boards = [{"Id": "main", "Name": "软木板", "File": "board.json"}]

    chosen = None
    if board_query:
        q = board_query.strip().lower()
        for b in boards:
            if b.get("Id", "").lower() == q or b.get("Name", "").lower() == q:
                chosen = b
                break
        if chosen is None:
            for b in boards:
                if q in b.get("Name", "").lower():
                    chosen = b
                    break
        if chosen is None:
            names = ", ".join(b.get("Name", b.get("Id", "")) for b in boards)
            raise SystemExit(f"找不到木板 '{board_query}'，可用木板：{names}")
    else:
        chosen = next((b for b in boards if b.get("Id") == current_id), boards[0])

    file_path = data_dir / (chosen.get("File") or "board.json")
    if not file_path.exists():
        raise SystemExit(f"找不到木板数据文件：{file_path}")

    return chosen.get("Name") or "软木板", json.loads(file_path.read_text(encoding="utf-8-sig"))


def build_graph(board: dict[str, Any]) -> dict[str, Any]:
    nodes: dict[str, dict[str, Any]] = {}

    for n in board.get("Inbox") or []:
        nid = n["Id"]
        text = n.get("Text") or ""
        nodes[nid] = {
            "id": nid,
            "kind": "note",
            "title": one_line(text, 64),
            "detail": text,
            "status": "inbox",
        }

    for s in board.get("Sheets") or []:
        sid = s["Id"]
        items = s.get("Items") or []
        done = sum(1 for i in items if i.get("State") not in (None, "Open", 0))
        lines = []
        for i in items:
            st = i.get("State")
            mark = "x" if st in ("Done", 1) else "-" if st in ("Struck", 2) else " "
            lines.append(f"- [{mark}] {i.get('Text', '')}")
        nodes[sid] = {
            "id": sid,
            "kind": f"sheet:{s.get('Kind', 'other')}",
            "title": one_line(s.get("Title") or "", 48),
            "detail": "\n".join(lines),
            "status": "done" if items and done == len(items) else f"{done}/{len(items)}",
        }

    for c in board.get("Clips") or []:
        cid = c["Id"]
        notes = c.get("Notes") or []
        detail = "\n".join(f"- {one_line(x.get('Text', ''), 60)}" for x in notes[:8])
        nodes[cid] = {
            "id": cid,
            "kind": "clip",
            "title": one_line(c.get("Title") or "", 48),
            "detail": detail,
            "status": f"{len(notes)} notes",
        }

    for p in board.get("Photos") or []:
        pid = p["Id"]
        cap = p.get("Caption") or ""
        nodes[pid] = {
            "id": pid,
            "kind": "photo",
            "title": one_line(cap, 48) if cap.strip() else "（无说明图片）",
            "detail": cap,
            "status": "photo",
        }

    links = [
        {
            "id": l.get("Id", ""),
            "from": l["From"],
            "to": l["To"],
            "label": (l.get("Label") or "").strip(),
            "color": l.get("Color") or "red",
            "directed": bool(l.get("Directed", True)),
        }
        for l in (board.get("Links") or [])
        if l.get("From") in nodes and l.get("To") in nodes
    ]

    out_adj: dict[str, list[dict[str, Any]]] = {nid: [] for nid in nodes}
    in_deg: dict[str, int] = {nid: 0 for nid in nodes}
    undir: dict[str, set[str]] = {nid: set() for nid in nodes}
    for l in links:
        undir[l["from"]].add(l["to"])
        undir[l["to"]].add(l["from"])
        out_adj[l["from"]].append(l)
        if l["directed"]:
            in_deg[l["to"]] += 1

    # 环路检测（有向边）
    color_state: dict[str, int] = {}
    has_cycle = False

    def dfs_cycle(u: str) -> bool:
        color_state[u] = 1
        for edge in out_adj[u]:
            if not edge["directed"]:
                continue
            v = edge["to"]
            st = color_state.get(v, 0)
            if st == 1 or (st == 0 and dfs_cycle(v)):
                return True
        color_state[u] = 2
        return False

    for nid in nodes:
        if color_state.get(nid, 0) == 0 and dfs_cycle(nid):
            has_cycle = True
            break

    # 连通分量与根节点
    seen: set[str] = set()
    components: list[list[str]] = []
    for nid in nodes:
        if not undir[nid] or nid in seen:
            continue
        comp: list[str] = []
        q = deque([nid])
        seen.add(nid)
        while q:
            cur = q.popleft()
            comp.append(cur)
            for nxt in undir[cur]:
                if nxt not in seen:
                    seen.add(nxt)
                    q.append(nxt)
        components.append(comp)

    connected_ids = {nid for nid, nbrs in undir.items() if nbrs}
    roots = [nid for nid in connected_ids if in_deg[nid] == 0 and out_adj[nid]]
    for comp in components:
        if not any(nid in roots for nid in comp):
            roots.append(comp[0])

    def tag(nid: str) -> str:
        return f"[{nid}:{one_line(nodes[nid]['title'], 24)}]"

    chains: list[str] = []

    def walk(cur: str, path: str, visited: set[str], depth: int) -> None:
        if len(chains) >= 60 or depth >= 12:
            chains.append(path + " …")
            return
        edges = [e for e in out_adj[cur] if e["to"] not in visited]
        if not edges:
            if depth > 0:
                chains.append(path)
            return
        for e in edges:
            lbl = e["label"]
            if e["directed"]:
                sep = f" -({lbl})-> " if lbl else " -> "
            else:
                sep = f" -({lbl})-- " if lbl else " -- "
            visited.add(e["to"])
            walk(e["to"], path + sep + tag(e["to"]), visited, depth + 1)
            visited.remove(e["to"])
            if len(chains) >= 60:
                return

    for r in roots:
        walk(r, tag(r), {r}, 0)
        if len(chains) >= 60:
            break

    if not chains and links:
        for l in links[:60]:
            lbl = l["label"]
            sep = (f" -({lbl})-> " if lbl else " -> ") if l["directed"] else (f" -({lbl})-- " if lbl else " -- ")
            chains.append(tag(l["from"]) + sep + tag(l["to"]))

    return {
        "has_cycle": has_cycle,
        "roots": roots,
        "chains": chains,
        "nodes": list(nodes.values()),
        "links": links,
    }


def render_mermaid(graph: dict[str, Any]) -> str:
    linked_ids = {l["from"] for l in graph["links"]} | {l["to"] for l in graph["links"]}
    lines = ["flowchart LR"]
    for n in graph["nodes"]:
        if n["id"] in linked_ids or not graph["links"]:
            lines.append(f'  n_{n["id"]}["{mermaid_escape(one_line(n["title"], 32))}"]')
    for l in graph["links"]:
        arrow = "-->" if l["directed"] else "---"
        lbl = f'|"{mermaid_escape(l["label"])}"|' if l["label"] else ""
        lines.append(f'  n_{l["from"]} {arrow}{lbl} n_{l["to"]}')
    return "\n".join(lines)


def render_markdown(board_name: str, graph: dict[str, Any]) -> str:
    lines = [
        f"# {board_name}（思维导图与思维链）",
        "",
        f"- 节点数：{len(graph['nodes'])}",
        f"- 连线数：{len(graph['links'])}",
    ]
    if graph["has_cycle"]:
        lines.append("- 提示：图中存在循环依赖/环路")
    lines.append("")

    if graph["chains"]:
        lines.append("## 思维链路径")
        for c in graph["chains"]:
            lines.append(f"- {c}")
        lines.append("")

    if graph["links"]:
        lines.append("## 拓扑图（Mermaid）")
        lines.append("```mermaid")
        lines.append(render_mermaid(graph))
        lines.append("```")
        lines.append("")

    lines.append("## 节点详情")
    for n in graph["nodes"]:
        lines.append(f"### [{n['id']}] {n['title']} ({n['kind']} · {n['status']})")
        detail = (n["detail"] or "").strip()
        if detail and detail != n["title"].strip():
            lines.append(detail)
        lines.append("")

    return "\n".join(lines).rstrip()


def main() -> int:
    parser = argparse.ArgumentParser(description="读取 CorkBoard 图钉连线思维导图并导出给 AI。")
    parser.add_argument("mode", nargs="?", default="summary", choices=["summary", "chains", "mermaid", "json"])
    parser.add_argument("--data", type=Path, default=default_data_dir(), help="CorkBoard 数据目录（默认 ~/.corkboard）")
    parser.add_argument("--board", type=str, default=None, help="指定木板名或 Id（默认当前木板）")
    parser.add_argument("--out", type=Path, default=None, help="写入到文件而非 stdout")
    args = parser.parse_args()

    board_name, board_data = load_board(args.data, args.board)
    graph = build_graph(board_data)

    if args.mode == "summary":
        output = render_markdown(board_name, graph)
    elif args.mode == "chains":
        output = "\n".join(graph["chains"]) if graph["chains"] else "（当前木板还没有图钉连线）"
    elif args.mode == "mermaid":
        output = render_mermaid(graph)
    else:
        output = json.dumps({"board": board_name, **graph}, ensure_ascii=False, indent=2)

    if args.out:
        args.out.parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text(output + "\n", encoding="utf-8")
    else:
        if hasattr(sys.stdout, "reconfigure"):
            sys.stdout.reconfigure(encoding="utf-8")
        print(output)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
