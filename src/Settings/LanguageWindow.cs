using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CorkBoard;

/// <summary>
/// 第一次打开时选语言：软木板上钉两张便签，各用自己的语言写。
/// 在主窗口和新手教程之前出现；关掉窗口等于用默认选中的那个。
/// </summary>
public sealed class LanguageWindow : Window
{
    private static readonly (string Id, string Name, string Hint, string Button, int Color, string Pin)[] Options =
    {
        (L.Chinese, "简体中文", "以后可以在设置里更改", "继续", 0, "idea"),
        (L.English, "English", "You can change this later in Settings", "Continue", 3, "todo"),
    };

    private readonly Border[] _rings = new Border[Options.Length];
    private readonly TextBlock _buttonText = new() { FontSize = 16 };
    private int _selected;

    public string Choice => Options[_selected].Id;

    public LanguageWindow(string initial)
    {
        Title = "软木板 · CorkBoard";
        Icon = Pixel.AppIcon;
        FontFamily = (FontFamily)Application.Current.FindResource("PixelFont");
        FontSize = 16;
        Foreground = Pixel.Ink;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Aliased);
        Background = Pixel.TileBrush(Pixel.Material(0));
        _selected = Math.Max(0, Array.FindIndex(Options, o => o.Id == initial));

        var root = new StackPanel { Margin = new Thickness(40, 28, 40, 28) };

        // 标题：一张横贴的纸条，两种语言各一行
        var label = new Grid { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 28) };
        label.Children.Add(new PixelFrame { Fill = Pixel.Paper, ShadowDepth = 2 });
        var labelText = new StackPanel { Margin = new Thickness(28, 10, 30, 14) };
        labelText.Children.Add(new TextBlock { Text = "选择语言", FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center });
        labelText.Children.Add(new TextBlock { Text = "Choose your language", Foreground = Pixel.Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
        label.Children.Add(labelText);
        root.Children.Add(label);

        var notes = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < Options.Length; i++)
            notes.Children.Add(MakeNote(i));
        root.Children.Add(notes);

        var go = new Button
        {
            Style = Ui.Style("PixelBtn"),
            Background = Pixel.Brush(0xF7D154),
            Content = _buttonText,
            MinWidth = 160,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 28, 0, 0),
            IsDefault = true,
        };
        AutomationProperties.SetAutomationId(go, "LanguageContinue");
        go.Click += (_, _) => Confirm();
        root.Children.Add(go);

        Content = root;
        Select(_selected);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Up) { Select(0); e.Handled = true; }
            else if (e.Key is Key.Right or Key.Down) { Select(Options.Length - 1); e.Handled = true; }
            else if (e.Key == Key.Escape) { Confirm(); e.Handled = true; }
        };
    }

    private FrameworkElement MakeNote(int index)
    {
        var o = Options[index];
        const double width = 216, height = 168;

        var card = new Grid { Width = width, Height = height };
        card.Children.Add(new PixelFrame { Fill = Pixel.NoteColors[o.Color], ShadowDepth = 3, DogEar = 8, Speckle = true });

        var text = new StackPanel { Margin = new Thickness(20, 40, 22, 18) };
        text.Children.Add(new TextBlock { Text = o.Name, FontSize = 24, Foreground = Pixel.Ink });
        text.Children.Add(new TextBlock
        {
            Text = o.Hint,
            Foreground = Pixel.Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
        });
        card.Children.Add(text);

        var pin = Ui.Sprite(Pixel.Pin(o.Pin));
        pin.HorizontalAlignment = HorizontalAlignment.Center;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(0, -6, 0, 0);
        card.Children.Add(pin);

        // 选中框：和新手教程的聚光灯同一种黄
        var ring = new Border
        {
            BorderBrush = Pixel.Brush(0xF7D154),
            BorderThickness = new Thickness(Pixel.U * 2),
            Margin = new Thickness(-10),
            IsHitTestVisible = false,
        };
        _rings[index] = ring;

        var holder = new Grid { Margin = new Thickness(index == 0 ? 0 : 18, 6, index == 0 ? 18 : 0, 6) };
        holder.Children.Add(ring);
        holder.Children.Add(card);

        var button = new Button
        {
            Style = Ui.Style("BareBtn"),
            Content = holder,
            Cursor = Cursors.Hand,
            Focusable = false,
            Padding = new Thickness(10),
        };
        AutomationProperties.SetAutomationId(button, "Language_" + o.Id);
        AutomationProperties.SetName(button, o.Name);
        button.Click += (_, _) => Select(index);
        button.MouseDoubleClick += (_, _) => { Select(index); Confirm(); };
        return button;
    }

    private void Select(int index)
    {
        _selected = index;
        for (int i = 0; i < _rings.Length; i++)
            _rings[i].Visibility = i == index ? Visibility.Visible : Visibility.Hidden;
        _buttonText.Text = Options[index].Button + "  ›";
        Title = index == 0 ? "软木板" : "CorkBoard";
    }

    private void Confirm()
    {
        DialogResult = true;
    }
}
