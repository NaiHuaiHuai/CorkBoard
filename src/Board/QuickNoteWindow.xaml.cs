using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CorkBoard;

/// <summary>速记便签。Esc 只是收起，写了一半的内容下次打开还在。</summary>
public partial class QuickNoteWindow : Window
{
    private readonly Action<string, int, string?> _onSave;
    private readonly Func<string?> _importClipboard;
    private readonly Func<string, string?> _importFile;
    private int _color;
    private string? _image;

    /// <param name="onSave">文字、颜色、图片文件名（没贴图时为 null）。</param>
    public QuickNoteWindow(Action<string, int, string?> onSave, Func<string?> importClipboard, Func<string, string?> importFile)
    {
        _onSave = onSave;
        _importClipboard = importClipboard;
        _importFile = importFile;
        InitializeComponent();

        // 粘贴图片：剪贴板里只有图片（没有文字）时才拦下，复制文字照常粘贴
        Input.PreviewKeyDown += (_, e) =>
        {
            if (!Shortcuts.Matches(Shortcuts.PasteImage, e)) return;
            bool hasText;
            try { hasText = Clipboard.ContainsText(); } catch (System.Runtime.InteropServices.COMException) { return; }
            if (hasText) return;
            if (_importClipboard() is { } name) { SetImage(name); e.Handled = true; }
        };
        AllowDrop = true;
        PreviewDragOver += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(PhotoStore.LooksLikeImage))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        };
        PreviewDrop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            foreach (string file in files.Where(PhotoStore.LooksLikeImage))
                if (_importFile(file) is { } name) { SetImage(name); e.Handled = true; break; }
        };
        RemoveImage.Click += (_, _) => { SetImage(null); Input.Focus(); };

        PinImage.Source = Pixel.Pin("bug");
        string[] names = { L.T("黄色"), L.T("粉色"), L.T("绿色"), L.T("蓝色") };
        for (int i = 0; i < Pixel.NoteColors.Length; i++)
        {
            int index = i;
            var swatch = new Button
            {
                Style = (Style)Application.Current.FindResource("PixelBtn"),
                Background = Pixel.NoteColors[i],
                Width = 26,
                Height = 26,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 4, 0),
            };
            AutomationProperties.SetName(swatch, names[i]);
            swatch.Click += (_, _) => { SetColor(index); Input.Focus(); };
            Swatches.Children.Add(swatch);
        }
        SetColor(0);

        Input.TextChanged += (_, _) => Hint.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SetImage(null);
        SaveButton.Click += (_, _) => Commit();
        PreviewKeyDown += OnKey;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not TextBox and not Button) DragMove();
        };
    }

    /// <summary>贴上或去掉图片。有图片时，便签会变成一张相片，文字当说明。</summary>
    private void SetImage(string? name)
    {
        _image = name;
        AttachmentImage.Source = name is null ? null : PhotoStore.Load(PhotoStore.PathOf(PhotoStore.DataDir, name), 440);
        Attachment.Visibility = name is null ? Visibility.Collapsed : Visibility.Visible;
        Hint.Text = name is null ? L.T("想到什么就写什么…（也可以粘贴图片）") : L.T("给图片写一句说明（可以不写）");
    }

    private void SetColor(int index)
    {
        _color = index;
        Paper.Fill = Pixel.NoteColors[index];
    }

    /// <summary>只有一块木板时不显示；有多块时写明贴到哪块。</summary>
    public void SetTarget(string? boardName)
    {
        TargetText.Text = boardName is null ? "" : L.T($"贴到「{boardName}」");
        TargetText.Visibility = boardName is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Open()
    {
        var area = SystemParameters.WorkArea;
        if (!IsVisible)
        {
            Left = Math.Round(area.Left + (area.Width - Width) / 2);
            Top = Math.Round(area.Top + (area.Height - Height) / 2);
        }
        SaveButton.Content = L.T($"贴上  {Shortcuts.Label(Shortcuts.QuickSave)}");
        Show();
        Activate();
        Input.Focus();
        Input.CaretIndex = Input.Text.Length;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
        else if (Shortcuts.Matches(Shortcuts.QuickSave, e))
        {
            Commit();
            e.Handled = true;
        }
    }

    private void Commit()
    {
        string text = Input.Text.Trim();
        string? image = _image;
        if (text.Length == 0 && image is null)
        {
            Hide();
            return;
        }
        Input.Clear();
        SetImage(null);
        Hide();
        _onSave(text, _color, image);
        // 下一张换个颜色，板上更好看
        SetColor((_color + 1) % Pixel.NoteColors.Length);
    }
}
