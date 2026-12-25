# 软木板 CorkBoard

**[中文](#中文) · [English](#english)**

一块挂在电脑上的像素风软木板：想到什么随手贴一张便签，攒多了交给 AI，整理成一张张能勾选的清单。

A pixel-art cork board for Windows: jot down sticky notes in a second, then let AI turn them into checklists.

<!-- 在这里放一两张截图效果最好 / A screenshot or two works best here: ![CorkBoard](docs/screenshot.png) -->

---

## 中文

### 这是什么

软木板适合记工作灵感、代码 bug、游戏点子这类“想到就要记、回头再理”的东西。在任何软件里按一个快捷键就能记一张便签，攒多了交给 AI 整理成清单；整个界面都是手绘风格的像素软木板，便签、夹子、抽屉、胶带座都像真的一样摆在板上。

### 主要功能

- **随手记**：在任何软件里按 `Ctrl+Alt+N` 弹出便签，写完按 `Ctrl+Enter` 贴到板上；也能直接粘贴截图。
- **交给 AI 整理**：把散落的便签整理成可勾选、可划掉的清单。先预览，确认后才贴上，随时可以撤销。整理出好几张时，可以分开贴，也可以合成一张、分成几个大标题。
- **支持多种 AI**：Claude、ChatGPT、Grok 可以用账号登录（通过各自的官方命令行工具），也可以用 API Key 接 Gemini、DeepSeek 或任何兼容 OpenAI 接口的服务。
- **夹子**：同一主题的便签夹在一起，一页一页翻看。
- **多块木板**：工作、生活、不同项目分开放，`Ctrl+Tab` 切换。
- **贴图片和截图**：粘贴、拖入，或者在任何软件里按 `Ctrl+Alt+P` 框选屏幕直接钉上；还能在图上画像素风的圈、框和箭头。
- **抽屉和胶带**：做完的清单收进左边框里的抽屉；用右边栏的胶带座把几张清单粘成一组一起移动。
- **大底板与图钉红线**：右键按住拖动（或中键拖动）平移无限软木底板，滚轮以光标为中心缩放，右下角可一键回 `100%` 或「全览」；按住任意便签、清单、夹子或图片顶部的图钉拖出像素红线，串成思维导图和思维链（双击线写关系标签，右键换色、切换方向或剪断）。
- **搜索**：`Ctrl+F` 跨所有木板搜便签、清单、夹子和图片说明。
- **自动备份**：每天自动备份所有木板和图片，可以一键恢复。
- **中文 / English**：第一次打开先选界面语言，之后在设置里随时切换。
- **快捷键全部可改**，第一次打开有新手教程。

### 1.2.0 更新内容

**新增**
- **中英文界面**：第一次打开先选择语言，之后可以在设置里随时切换；AI 整理出的清单和便签原文用同一种语言。附带英文说明 `README.en.txt`。
- **看图页重新设计**：像素风“看片台”，顶栏改成统一高度的分段控件：缩小、比例读数、放大、适合窗口、1:1，图标全部是像素画。
- **滚轮缩放**：在看图页直接滚动滚轮就能放大缩小，以光标指着的位置为中心；放大后按住左键拖动查看，`Shift+滚轮` 上下滚动。
- **标记工具面板**：标记时左边滑出一块纸质工具面板，有圈、框、箭头三种工具，8 种颜色，细、中、粗、特粗 4 档笔画，还有当前画笔预览。快捷键：`Ctrl+Z` 撤销一笔，`1`–`4` 切换粗细，`Esc` 退出。

**修复**
- 标记时画的圈和箭头不从鼠标位置开始（图片居中显示时会往左上偏）。
- 另存的标记图片边缘发糊、最细的线变成暗红色；现在每一笔都是硬边像素块。
- 程序文件属性里的版本号后面多出一长串提交编号。

### 下载和使用

1. 到 [Releases](../../releases) 下载最新的 `CorkBoard-vX.X.X-win-x64.zip`。
2. 解压后双击 `CorkBoard.exe` 就能用，不用安装（适用于 64 位 Windows 10 / 11）。
3. 程序没有数字签名，Windows 可能提示“已保护你的电脑”，点“更多信息”→“仍要运行”。

记便签、夹子、清单都不需要 AI；只有“整理”功能需要在设置里选一个 AI。

### 数据和隐私

- 所有数据都存在本机的 `%USERPROFILE%\.corkboard\` 目录，不上传到任何服务器。
- API Key 用 Windows 的加密（DPAPI）保存，只有当前用户能解开。
- 只有点“整理”时，便签的文字才会发给你选的那个 AI；图片本身不会发送。

---

## English

### What it is

CorkBoard is for the stuff you need to write down *right now* and sort out later: work ideas, code bugs, game ideas. Press one shortcut from any app to jot a note; when they pile up, let an AI sort them into checklists. The whole app is a hand-drawn pixel-art cork board, with notes, clips, a drawer and a tape dispenser that look and behave like the real thing.

### Features

- **Quick notes**: press `Ctrl+Alt+N` from any app, type, then `Ctrl+Enter` to pin it. You can paste screenshots too.
- **Sort with AI**: turn loose notes into checklists you can tick off or strike out. You preview the result first and nothing is pinned until you OK it; you can always undo. When the AI makes several lists, keep them separate or merge them into one list with sections.
- **Many AIs**: sign in with your Claude, ChatGPT or Grok account (through their official command-line tools), or use an API key for Gemini, DeepSeek or any OpenAI-compatible service.
- **Clips**: clip notes on the same topic together and flip through them page by page.
- **Multiple boards**: keep work, life and projects apart; `Ctrl+Tab` switches.
- **Photos and screenshots**: paste or drag images in, or press `Ctrl+Alt+P` from any app to grab part of the screen; mark them up with pixel-art circles, boxes and arrows.
- **Drawer and tape**: put finished lists away in the drawer built into the left frame; use the tape dispenser on the right rail to tape lists together so they move as one.
- **Infinite board & pin threads**: right-drag (or middle-drag) to pan the seamless cork board, scroll to zoom around the cursor, and use the bottom-right zoom bar to reset to `100%` or fit all items. Drag from any note, list, clip, or photo pin to string pixel-art threads into mind maps and chains (double-click to label, right-click to recolor, toggle direction, or cut).
- **Search**: `Ctrl+F` searches notes, lists, clips and captions on every board.
- **Automatic backups**: every board and image is backed up daily and can be restored in one click.
- **中文 / English**: pick a language the first time you open it, and switch anytime in Settings.
- **Every shortcut can be changed**, and there's a quick tour the first time you open it.

### What's new in 1.2.0

**New**
- **English interface**: choose Chinese or English on first launch and switch anytime in Settings; AI-sorted lists come out in the same language as your notes. An English guide, `README.en.txt`, is included.
- **Redesigned photo viewer**: a pixel-art "light table" with a matching toolbar: zoom out, zoom readout, zoom in, fit and 1:1, all as pixel-art icons of the same size.
- **Scroll to zoom**: scroll the mouse wheel to zoom around the cursor; drag to pan when zoomed in, and use `Shift+wheel` to scroll.
- **Mark-up panel**: a paper tool panel slides in with circle, box and arrow tools, 8 colors, 4 stroke widths (thin to extra thick) and a live pen preview. Shortcuts: `Ctrl+Z` undo, `1`–`4` stroke width, `Esc` to leave.

**Fixed**
- Circles and arrows didn't start where you pressed the mouse (they were offset when the photo was centered).
- Saved mark-ups had blurry edges and the thinnest lines came out dull; every stroke is now crisp pixels.
- The version in the file's properties had a long commit hash tacked on.

### Download

1. Get the latest `CorkBoard-vX.X.X-win-x64.zip` from [Releases](../../releases).
2. Unzip it and double-click `CorkBoard.exe`; nothing to install (64-bit Windows 10 / 11).
3. The app isn't digitally signed, so Windows may show "Windows protected your PC"; click "More info" → "Run anyway".

Notes, clips and lists work without any AI; only sorting needs one, picked in Settings.

### Data and privacy

- Everything is stored locally in `%USERPROFILE%\.corkboard\`; nothing is uploaded to a server.
- API keys are encrypted with Windows DPAPI, so only your Windows user can read them.
- Note text is sent to the AI you chose only when you click Sort; images themselves are never sent.

---

## 从源码构建 / Build from source

需要 / Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

源码都在 `src` 文件夹里，按功能分组 / All source code lives in `src`, grouped by feature:

| 文件夹 / Folder | 内容 / Contents |
|---|---|
| `src/Board` | 板面、视口平移缩放、图钉连线与图分析、便签、清单、夹子、抽屉、胶带、新手教程 / board, viewport, pin threads & graph analysis, notes, lists, clips, drawer, tape, tour |
| `src/Photos` | 贴图、看图、标记、截图 / photos, viewer, mark-up, screen capture |
| `src/AI` | 各家 AI 的接入和整理（支持思维链拓扑）/ AI providers and sorting (chain-aware) |
| `src/Settings` | 快捷键、备份、语言 / shortcuts, backups, language |
| `src/Assets` | 字体、图标、像素图、语言包 / fonts, icons, pixel art, language files |
| `tools` | 零依赖 Python 思维链读取/导出脚本（`corkboard_graph.py`）/ zero-dependency Python CLI for reading/exporting graphs for AI agents |

### 视口快捷键与 AI 思维链脚本 / Viewport shortcuts & AI graph script

- 视口快捷键 / Viewport: `Ctrl+0` 回到 100% 与原点（Reset）、`Ctrl+Shift+0` 居中全览全部卡片（Fit all）、`Ctrl++` / `Ctrl+-` 缩放、`Shift+滚轮` 横向平移。
- 导出给外部 AI / Export for external AI agents:

```powershell
python tools/corkboard_graph.py summary
python tools/corkboard_graph.py chains --board 工作
python tools/corkboard_graph.py mermaid
python tools/corkboard_graph.py json --out graph.json
```

在仓库根目录运行 / From the repository root:

```powershell
dotnet run --project src
```

打包成单个 exe 和压缩包 / Publish a single exe and the zip:

```powershell
dotnet publish src -p:PublishProfile=Share
```

```powershell
.\package.ps1 -Version 1.2.0
```

## 用到的开源资源 / Credits

- 界面字体 / UI font: [Fusion Pixel 缝合像素字体](https://github.com/TakWolf/fusion-pixel-font), SIL Open Font License 1.1 — see `Assets/FusionPixel-LICENSE.txt`.

## 作者 / Author

- 邮箱 / Email: naihuaihuai2468@gmail.com
- GitHub: [NaiHuaiHuai](https://github.com/NaiHuaiHuai)
