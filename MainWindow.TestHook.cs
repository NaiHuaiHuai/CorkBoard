#if DEBUG
using System.Windows;
using System.Windows.Threading;

namespace CorkBoard;

/// <summary>
/// 只在调试版里有：设环境变量 CORKBOARD_OPEN 直接打开某个面板，方便不动鼠标截图检查界面。
/// 发布版（Release）不会编译这段。
/// </summary>
public partial class MainWindow
{
    private void HookTestOpen()
    {
        if (Environment.GetEnvironmentVariable("CORKBOARD_OPEN") is not { Length: > 0 } what) return;
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => TestOpen(what), DispatcherPriority.ContextIdle);
    }

    private void TestOpen(string what)
    {
        switch (what)
        {
            case "clip": ShowClipViewer(Data.Clips[0]); break;
            case "clip-empty": ShowClipViewer(new Clip { Title = "Empty clip" }); break;
            case "quick": ((App)Application.Current).ShowQuickNote(); break;
            case "drawer": ShowDrawer(); break;
            case "search": ShowSearch(); break;
            case "photo": ShowPhoto(Data.Photos![0]); break;
            case "rack": ShowBoardRack(); break;
            case "newboard": NewBoard(); break;
            case "newclip": ShowNewClip(); break;
            case "deleteboard": DeleteBoard(_store.Index.Boards[0]); break;
            case "organize": StartOrganize(); break;
            case "request": BeginLoose(null); break;
            case "undo": ConfirmUndo(); break;
            case "error": ShowOrganizeError(new AiException("x", notLoggedIn: true)); break;
            case "preview":
                _organizeClip = null;
                _organizeSource = Data.Inbox.ToList();
                const string json = """
                    {"summary":"Sorted 3 notes into 2 lists","new_sheets":[{"key":"a","title":"Login bugs","kind":"bug"},{"key":"b","title":"Ideas","kind":"idea"}],
                     "items":[{"sheet":"a","text":"Login button ignores the second click","detail":"Seen on Windows 11","code":"","project":"","priority":"high","source_note_ids":["n1"]},
                              {"sheet":"b","text":"Let players share a lighter","detail":"","code":"","project":"","priority":"low","source_note_ids":["n2"]}],
                     "skipped":[{"note_id":"n3","reason":"Personal errand, not work"}]}
                    """;
                ShowPreview(Organizer.Parse(json, Data, _organizeSource));
                break;
        }
    }
}
#endif
