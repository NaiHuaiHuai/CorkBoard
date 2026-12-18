CorkBoard v1.2.0

A pixel-art cork board for quick notes. Jot things down, then let AI sort them into checklists.
Works on 64-bit Windows 10 / 11. Nothing to install: just double-click CorkBoard.exe.


[You may see a security warning the first time]
This program isn't digitally signed, so Windows may say "Windows protected your PC".
If you trust where the file came from, click "More info" and then "Run anyway".


[How to use it]
1. Press Ctrl+Alt+N from any app to jot a note, then Ctrl+Enter to pin it.
2. Drag notes on the same topic onto a clip to group them. Click the clip to flip through its pages.
3. Click "Sort with Claude" (or whichever AI you picked) to turn notes into checklists. Nothing goes on the board until you OK it. If you get several lists, you can keep them separate or merge them into one (each becomes a section; double-click a section title to rename it).
4. Right-click a note or list to delete it. You can undo within 6 seconds.
5. Use the tape dispenser in the right-hand frame to tape lists together: click the dispenser, then click two lists. Right-click, Esc or clicking the dispenser again cancels. Taped lists move as one; right-click a list to peel the tape off.
6. Photos: press Ctrl+V on the board to paste a screenshot, drag image files into the window, or right-click an empty spot and choose "Choose image file…". Drag the bottom-right corner to resize, double-click to view it large (scroll to zoom, drag to pan), and double-click the bottom strip to add a caption. You can drag photos onto a clip too; "Unclip" pins one back to the board. Images are copied into CorkBoard's data folder and are never sent to the AI (when sorting a clip, only captions are sent).
7. Click the board name at the top to add, switch, rename or delete boards, so you can keep different things apart. Ctrl+Tab switches quickly.
8. Screenshots: press Ctrl+Alt+P from any app, drag a box, add a caption and press Enter to pin it to the current board. You can also paste or drop images into a quick note; it becomes a photo with a caption.
9. Search: press Ctrl+F to search notes, lists, clip pages, captions and the drawer on every board. Press Enter to jump there.
10. Drawer: there's a drawer built into the left frame. Drag finished lists onto its handle (or right-click a list and choose "Put in Drawer") to put them away. Click the handle or press Ctrl+D to pull it open; you can take lists back out. Click outside or press Esc to close it.
11. Mark Up: double-click a photo, then click "Mark Up" to draw circles, boxes and arrows. "Save Copy" saves a new image and leaves the original alone.
12. Every shortcut can be changed in Settings → Shortcuts. If a new one doesn't respond, another app or your input method may be using it, so try a different one.

The first time you open CorkBoard you pick a language, then get a quick tour. Use the arrow keys or Enter to move through it and Esc to close it. Check "Don't show again" at the end to stop it from showing every time; you can replay it from Settings. You can switch languages anytime in Settings.

Closing the window just hides it in the tray. To quit, right-click the tray icon.


[Sorting needs an AI]
Notes, clips and lists work without AI. To sort, pick a service in Settings → Change:

- Claude: sign in with your account. Needs Claude Code installed and signed in on this PC.
- ChatGPT: sign in with your account (needs the Codex CLI installed and signed in), or use an API key.
- Grok: sign in with your account (needs Grok Build installed and signed in, plus a matching subscription), or use an API key.
- Gemini, DeepSeek: API key.
- Custom: any other OpenAI-compatible service, like Kimi, Qwen or a local Ollama.

Signing in uses your subscription's allowance. API usage is usually billed separately from a web subscription.
When you sort, your note text is sent to the AI service you picked. Grok's command-line tool also keeps session logs in %USERPROFILE%\.grok\sessions, which include your notes.
Sorted lists come back in the same language as your notes.


[Where your data lives]
Notes and lists: the %USERPROFILE%\.corkboard\ folder. Your first board is board.json, each new board gets its own board-xxxx.json, and boards.json keeps the list of boards.
Deleting a board doesn't really delete its file. It's renamed to .deleted-<date>.json, so you can get it back.
API keys: encrypted in keys.dat in the same folder. Only your Windows user account can unlock them.
Images: the images folder in the same place.
Backups: the first time you open CorkBoard each day, it zips up all your boards and images into the backups folder and keeps the latest 10. Restore one from Settings → Backup & Restore. API keys aren't included. Backups live in the same folder as your data, so copy the whole folder somewhere safe before switching computers or reinstalling Windows.
To uninstall, delete CorkBoard.exe and the folder above.


[Font]
The interface uses Fusion Pixel, licensed under the SIL Open Font License. See FusionPixel-LICENSE.txt.
