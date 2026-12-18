# 软木板 CorkBoard

一块挂在电脑上的**像素风软木板**：想到什么就随手贴一张便签，攒多了交给 AI，整理成一张张能勾选的清单。

适合记工作灵感、代码 bug、游戏点子这类“想到就要记、回头再理”的东西。

> A pixel-art cork board for Windows: jot down sticky notes in a second, then let AI turn them into checklists.

<!-- 在这里放一两张截图效果最好，比如：![软木板](docs/screenshot.png) -->

## 主要功能

- **随手记**：在任何软件里按一个快捷键，弹出一张便签，写完就贴到板上；也能直接粘贴截图。
- **交给 AI 整理**：把散落的便签整理成可勾选、可划掉的清单。先预览，确认后才贴上，随时可以撤销。整理出好几张时，可以分开贴，也可以合成一张、分成几个大标题。
- **支持多种 AI**：Claude、ChatGPT、Grok 可以用账号登录（通过各自的官方命令行工具），也可以用 API Key 接 Gemini、DeepSeek 或任何兼容 OpenAI 接口的服务。
- **夹子**：同一主题的便签夹在一起，一页一页翻看。
- **多块木板**：工作、生活、不同项目分开放，快捷键一键切换。
- **贴图片和截图**：粘贴、拖入，或者用截图快捷键框选屏幕直接钉上；还能在图上画像素风的圈、框和箭头。
- **抽屉和胶带**：做完的清单收进左边的抽屉；用右边的胶带座把几张清单粘成一组一起移动。
- **搜索**：跨所有木板搜便签、清单、夹子和图片说明。
- **自动备份**：每天自动备份所有木板和图片，可以一键恢复。
- **快捷键全部可改**，第一次打开有新手教程。

## 下载和使用

1. 到 [Releases](../../releases) 下载最新的 `CorkBoard-vX.X.X-win-x64.zip`。
2. 解压后双击 `CorkBoard.exe` 就能用，不用安装（适用于 64 位 Windows 10 / 11）。
3. 程序没有数字签名，Windows 可能提示“已保护你的电脑”，点“更多信息”→“仍要运行”。

记便签、夹子、清单都不需要 AI；只有“整理”功能需要在设置里选一个 AI。

## 数据和隐私

- 所有数据都存在本机的 `%USERPROFILE%\.corkboard\` 目录，不上传到任何服务器。
- API Key 用 Windows 的加密（DPAPI）保存，只有当前用户能解开。
- 只有点“整理”时，便签的文字才会发给你选的那个 AI；图片本身不会发送。

## 从源码构建

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```powershell
dotnet build -c Release
dotnet run
```

打包成单个 exe：

```powershell
dotnet publish -p:PublishProfile=Share
```

## 用到的开源资源

- 界面字体：[Fusion Pixel 缝合像素字体](https://github.com/TakWolf/fusion-pixel-font)，SIL Open Font License 1.1，协议见 `Assets/FusionPixel-LICENSE.txt`。

## 作者

- 邮箱：naihuaihuai2468@gmail.com
- GitHub：[NaiHuaiHuai](https://github.com/NaiHuaiHuai)
