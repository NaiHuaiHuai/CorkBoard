using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CorkBoard;

/// <summary>设置里的“备份和恢复”页。</summary>
public partial class MainWindow
{
    private void ShowBackups(Action back)
    {
        var body = new StackPanel();
        body.Children.Add(Heading(L.T("备份和恢复")));
        body.Children.Add(Ui.Text(L.T($"每天第一次打开软件时自动备份所有木板和图片，保留最近 {Backups.Keep} 份。API Key 不在备份里。"), Pixel.Muted));

        var list = new StackPanel { Margin = new Thickness(0, 12, 8, 0) };
        var backups = Backups.List(_store.Dir);
        if (backups.Count == 0)
            list.Children.Add(Ui.Text(L.T("还没有备份。"), Pixel.Muted));

        for (int i = 0; i < backups.Count; i++)
        {
            var backup = backups[i];
            var (boards, images) = Backups.Describe(backup);
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(Ui.Text(L.Stamp(backup.At, year: true), wrap: false));
            string reason = backup.Reason switch
            {
                Backups.Manual => L.T("手动"),
                Backups.BeforeRestore => L.T("恢复前"),
                _ => L.T("自动"),
            };
            var chip = Ui.Chip(reason, backup.Reason == Backups.Auto ? Pixel.Muted : Pixel.Brush(0x3D8FC4));
            chip.Margin = new Thickness(8, 0, 0, 0);
            top.Children.Add(chip);
            info.Children.Add(top);
            info.Children.Add(Ui.Text(L.T($"{boards} 块木板 · {images} 张图片 · {backup.Size / 1024.0 / 1024.0:0.0} MB"), Pixel.Muted, wrap: false));
            row.Children.Add(info);

            var restore = Ui.Btn(L.T("恢复"), () => ConfirmRestore(backup, () => ShowBackups(back)), id: $"BackupRestore{i}");
            Grid.SetColumn(restore, 1);
            row.Children.Add(restore);
            list.Children.Add(row);
        }

        body.Children.Add(new ScrollViewer
        {
            Content = list,
            MaxHeight = Math.Max(200, ActualHeight - 330),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        });

        var status = Ui.Text("", Pixel.Muted);
        AutomationProperties.SetAutomationId(status, "BackupStatus");
        body.Children.Add(status);

        var now = Ui.Btn(L.T("立即备份"), () =>
        {
            try
            {
                _store.Save();
                Backups.Create(_store.Dir, Backups.Manual);
                ShowBackups(back);
                Toast(L.T("备份好了"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                status.Foreground = Pixel.Red;
                status.Text = L.T($"备份失败：{e.Message}");
            }
        }, Accent, "BackupNow");
        var open = Ui.Btn(L.T("打开备份文件夹"), () =>
        {
            Directory.CreateDirectory(Backups.Folder(_store.Dir));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", Backups.Folder(_store.Dir)) { UseShellExecute = true });
        }, id: "BackupOpenFolder");
        body.Children.Add(ButtonRow(open, now, Ui.Btn(L.T("返回"), back, id: "BackupsBack")));
        ShowOverlay(body, 600, back);
    }

    private void ConfirmRestore(BackupInfo backup, Action back)
    {
        ShowConfirm(
            L.T($"恢复到 {backup.At:MM-dd HH:mm} 的备份？"),
            L.T("所有木板和图片会换成那时候的样子。现在的内容会先自动备份一份（标着「恢复前」），恢复错了还能换回来。恢复后软件会重新打开。"),
            L.T("恢复"),
            () =>
            {
                try
                {
                    _store.Save();
                    _store.Frozen = true;
                    Backups.Restore(_store.Dir, backup);
                    ((App)Application.Current).Restart();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    _store.Frozen = false;
                    Toast(L.T($"恢复失败：{e.Message}。恢复前的状态在备份列表里（标着「恢复前」）"));
                }
            },
            back);
    }
}
