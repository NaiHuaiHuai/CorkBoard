using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CorkBoard;

/// <summary>AI 设置页：选服务、填 Key、选模型、测试连接。</summary>
public partial class MainWindow
{
    private string AiName => AiService.Current(Settings).Name;

    /// <param name="back">点“完成”后回到哪里；为空就关闭面板。</param>
    private void ShowAiSettings(Action? back)
    {
        var provider = AiService.Current(Settings);
        var body = new StackPanel();
        body.Children.Add(Heading(L.T("整理便签用的 AI")));
        Action commitFields = () => { };

        // 一共几家，点一下就切换
        var picker = new WrapPanel();
        foreach (var option in AiProviders.All)
        {
            var pick = Ui.Btn(option.Name, () =>
            {
                Commit();
                Settings.AiProvider = option.Id;
                Save();
                UpdateChrome();
                ShowAiSettings(back);
            }, option.Id == provider.Id ? Accent : null, $"AiPick_{option.Id}");
            pick.Margin = new Thickness(0, 0, 8, 8);
            picker.Children.Add(pick);
        }
        body.Children.Add(picker);

        if (AccountCli.Supports(provider.Id))
        {
            // 这两家可以选：账号登录（官方命令行工具）或者 API Key
            bool account = AiService.UsesAccount(Settings, provider);
            var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
            void AddMode(string label, string value, bool active, string id)
            {
                var button = Ui.Btn(label, () =>
                {
                    commitFields();
                    Settings.AiAuthModes[provider.Id] = value;
                    Save();
                    UpdateChrome();
                    ShowAiSettings(back);
                }, active ? Accent : null, id);
                button.Margin = new Thickness(0, 0, 8, 0);
                modeRow.Children.Add(button);
            }
            AddMode(L.T("账号登录"), "account", account, "AiModeAccount");
            AddMode("API Key", "key", !account, "AiModeKey");
            body.Children.Add(modeRow);
            commitFields = account ? BuildAccountFields(body, provider) : BuildApiFields(body, provider);
        }
        else
        {
            if (provider.Id == "gemini")
            {
                var note = Ui.Text(L.T("Gemini 暂时只能用 API Key：账号登录要用 Antigravity CLI，它还没有通过工具权限测试。"), Pixel.Muted);
                note.Margin = new Thickness(0, 0, 0, 6);
                body.Children.Add(note);
            }
            else if (provider.Id == "deepseek")
            {
                var note = Ui.Text(L.T("DeepSeek 没有官方的账号登录工具，所以只能用 API Key。"), Pixel.Muted);
                note.Margin = new Thickness(0, 0, 0, 6);
                body.Children.Add(note);
            }
            commitFields = provider.IsClaudeCode ? BuildClaudeFields(body) : BuildApiFields(body, provider);
        }

        void Commit() => commitFields();
        void Done()
        {
            Commit();
            UpdateChrome();
            if (back is not null) back();
            else CloseOverlay();
        }
        body.Children.Add(ButtonRow(Ui.Btn(L.T("完成"), Done, Accent, "AiDone")));
        ShowOverlay(body, 660, Done);
    }

    private Action BuildAccountFields(StackPanel body, AiProvider provider)
    {
        string tool = AccountCli.ToolName(provider.Id);
        body.Children.Add(Ui.Text(
            L.T($"用 {tool} 登录你的 {provider.Name} 账号，额度算在你的会员里，不用填 Key。便签内容会发送到 {provider.Name} 的服务器。"), Pixel.Muted));

        string? exe = AccountCli.Locate(provider.Id);
        var status = Ui.Text("", Pixel.Muted);
        status.Margin = new Thickness(0, 8, 0, 8);
        AutomationProperties.SetAutomationId(status, "AiStatus");
        body.Children.Add(status);

        if (exe is null)
        {
            status.Foreground = Pixel.Red;
            status.Text = L.T($"这台电脑还没有安装 {tool}。在 PowerShell 里运行下面的命令安装，然后回到这里：");
            var command = Ui.CodeBlock(AccountCli.InstallCommand(provider.Id), Toast);
            AutomationProperties.SetAutomationId(command, "AiInstallCommand");
            body.Children.Add(command);
            return () => { };
        }

        body.Children.Add(Label(L.T("模型（留空就用工具的默认模型）")));
        var modelBox = Ui.Input(AiService.AccountModelOf(Settings, provider));
        AutomationProperties.SetAutomationId(modelBox, "AiModel");
        body.Children.Add(Ui.InputField(modelBox));

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var login = Ui.Btn(L.T("登录账号"), () => AccountCli.OpenLogin(exe), id: "AiAccountLogin");
        var test = Ui.Btn(L.T("测试连接"), () => { }, id: "AiTest");
        test.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(login);
        row.Children.Add(test);
        body.Children.Add(row);

        void Commit()
        {
            AiService.SetAccountModel(Settings, provider, modelBox.Text);
            Save();
        }

        test.Click += async (_, _) =>
        {
            Commit();
            test.IsEnabled = false;
            status.Foreground = Pixel.Muted;
            status.Text = L.T("正在测试…");
            try
            {
                using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                await AiService.TestAsync(Settings, _store.Keys, provider, cancel.Token);
                status.Foreground = Pixel.Green;
                status.Text = L.T("连接成功，账号可以用。");
            }
            catch (AiException ex)
            {
                status.Foreground = Pixel.Red;
                status.Text = ex.Message;
            }
            catch (OperationCanceledException)
            {
                status.Foreground = Pixel.Red;
                status.Text = L.T("2 分钟没有回应，请检查网络。");
            }
            finally
            {
                test.IsEnabled = true;
            }
        };

        status.Text = L.T("正在检查登录状态…");
        _ = ShowLoginStatusAsync();
        return Commit;

        async Task ShowLoginStatusAsync()
        {
            bool loggedIn = await AccountCli.IsLoggedInAsync(provider.Id, exe, CancellationToken.None);
            // 检查期间用户可能已经点了测试，不要盖掉结果
            if (status.Text != L.T("正在检查登录状态…")) return;
            status.Foreground = loggedIn ? Pixel.Green : Pixel.Red;
            status.Text = loggedIn ? L.T($"已登录。工具位置：{exe}") : L.T("还没有登录，点“登录账号”在弹出的窗口里登录。");
        }
    }

    private Action BuildClaudeFields(StackPanel body)
    {
        body.Children.Add(Ui.Text(L.T("用这台电脑上的 Claude Code，额度算在你的 Claude 套餐里，不用填 Key。"), Pixel.Muted));
        body.Children.Add(Label(L.T("程序位置（留空就自动查找）")));
        var pathBox = Ui.Input(Settings.ClaudePath);
        AutomationProperties.SetAutomationId(pathBox, "ClaudePath");
        body.Children.Add(Ui.InputField(pathBox));

        string? found = ClaudeRunner.Locate(Settings.ClaudePath);
        var status = Ui.Text(found is null ? L.T("没有找到 Claude Code") : L.T($"正在使用：{found}"), found is null ? Pixel.Red : Pixel.Muted);
        status.Margin = new Thickness(0, 4, 0, 0);
        body.Children.Add(status);
        if (found is not null)
        {
            var login = Ui.Btn(L.T("登录 Claude"), () => ClaudeRunner.OpenLogin(found), id: "AiClaudeLogin");
            login.HorizontalAlignment = HorizontalAlignment.Left;
            login.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(login);
        }

        return () =>
        {
            string value = pathBox.Text.Trim();
            if (value == Settings.ClaudePath) return;
            Settings.ClaudePath = value;
            Save();
        };
    }

    private Action BuildApiFields(StackPanel body, AiProvider provider)
    {
        body.Children.Add(Ui.Text(provider.IsCustom
            ? L.T("用于其他兼容 OpenAI 接口的服务，比如 Kimi、通义千问、智谱，或者本地的 Ollama。便签会发送到你填的地址。")
            : L.T($"便签内容会发送到 {provider.Name} 的服务器。API 通常按用量计费，和网页版会员是分开的。"), Pixel.Muted));

        // ---- Key：只显示尾号，不回显
        var keyStatus = Ui.Text("", Pixel.Muted);
        AutomationProperties.SetAutomationId(keyStatus, "AiKeyStatus");
        var keyLabel = Label(provider.IsCustom ? L.T("API Key（本地模型可以不填）") : "API Key");
        body.Children.Add(keyLabel);
        var keyBox = new PasswordBox { Style = Ui.Style("PixelPassword") };
        AutomationProperties.SetAutomationId(keyBox, "AiKey");
        AutomationProperties.SetName(keyBox, "API Key");
        body.Children.Add(new Border
        {
            Background = Pixel.Brush(0xFFF8E6),
            BorderBrush = Pixel.Ink,
            BorderThickness = new Thickness(2),
            Padding = new Thickness(8, 6, 8, 6),
            Child = keyBox,
        });

        var keyRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var clearKey = Ui.Btn(L.T("清除 Key"), () => { }, id: "AiClearKey");
        DockPanel.SetDock(clearKey, Dock.Right);
        keyRow.Children.Add(clearKey);
        if (provider.KeyUrl.Length > 0)
        {
            var getKey = Ui.Btn(L.T("去申请 Key"), () => AiService.OpenUrl(provider.KeyUrl), id: "AiGetKey");
            getKey.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(getKey, Dock.Right);
            keyRow.Children.Add(getKey);
        }
        keyStatus.VerticalAlignment = VerticalAlignment.Center;
        keyRow.Children.Add(keyStatus);
        body.Children.Add(keyRow);

        void ShowKeyState()
        {
            string? tail = _store.Keys.Tail(provider.Id);
            keyStatus.Text = tail is null ? L.T("还没有保存 Key") : L.T($"已加密保存，尾号 {tail}");
            clearKey.Visibility = tail is null ? Visibility.Collapsed : Visibility.Visible;
        }
        clearKey.Click += (_, _) =>
        {
            _store.Keys.Set(provider.Id, null);
            ShowKeyState();
        };
        ShowKeyState();

        // ---- 模型
        body.Children.Add(Label(provider.DefaultModel.Length > 0 ? L.T($"模型（留空就用 {provider.DefaultModel}）") : L.T("模型")));
        var modelRow = new DockPanel();
        var fetch = Ui.Btn(L.T("获取模型列表"), () => { }, id: "AiFetch");
        fetch.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(fetch, Dock.Right);
        modelRow.Children.Add(fetch);
        var modelBox = Ui.Input(Settings.AiModels.GetValueOrDefault(provider.Id, ""));
        AutomationProperties.SetAutomationId(modelBox, "AiModel");
        modelBox.VerticalContentAlignment = VerticalAlignment.Center;
        modelRow.Children.Add(Ui.InputField(modelBox));
        body.Children.Add(modelRow);

        var modelList = new WrapPanel();
        var modelScroll = new ScrollViewer
        {
            Content = modelList,
            MaxHeight = 110,
            Margin = new Thickness(0, 6, 0, 0),
            Visibility = Visibility.Collapsed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        body.Children.Add(modelScroll);

        // ---- 地址
        body.Children.Add(Label(provider.BaseUrl.Length > 0
            ? L.T($"接口地址（用代理或中转才要改，留空就用官方地址）")
            : L.T("接口地址（比如 https://api.moonshot.cn/v1 或 http://localhost:11434/v1）")));
        var urlBox = Ui.Input(Settings.AiUrls.GetValueOrDefault(provider.Id, ""));
        AutomationProperties.SetAutomationId(urlBox, "AiUrl");
        body.Children.Add(Ui.InputField(urlBox));

        // ---- 测试
        var testRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var test = Ui.Btn(L.T("测试连接"), () => { }, id: "AiTest");
        DockPanel.SetDock(test, Dock.Left);
        testRow.Children.Add(test);
        var status = Ui.Text("", Pixel.Muted);
        status.Margin = new Thickness(12, 0, 0, 0);
        status.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(status, "AiStatus");
        testRow.Children.Add(status);
        body.Children.Add(testRow);

        void Commit()
        {
            string key = keyBox.Password.Trim();
            if (key.Length > 0)
            {
                _store.Keys.Set(provider.Id, key);
                keyBox.Clear();
                ShowKeyState();
            }
            StoreOption(Settings.AiModels, provider.Id, modelBox.Text);
            StoreOption(Settings.AiUrls, provider.Id, urlBox.Text);
            Save();
        }

        fetch.Click += async (_, _) =>
        {
            Commit();
            fetch.IsEnabled = false;
            status.Foreground = Pixel.Muted;
            status.Text = L.T("正在获取模型列表…");
            try
            {
                string baseUrl = AiService.BaseUrlOf(Settings, provider);
                if (baseUrl.Length == 0) throw new AiException(L.T("请先填接口地址。"));
                var models = await OpenAiClient.ListModelsAsync(provider.Name, baseUrl, _store.Keys.Get(provider.Id), CancellationToken.None);
                modelList.Children.Clear();
                foreach (string id in models)
                {
                    var chip = Ui.Btn(id, () => { modelBox.Text = id; status.Foreground = Pixel.Muted; status.Text = L.T($"选了 {id}"); }, id: $"AiModel_{id}");
                    chip.Padding = new Thickness(8, 3, 10, 5);
                    chip.Margin = new Thickness(0, 0, 6, 6);
                    modelList.Children.Add(chip);
                }
                modelScroll.Visibility = models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                status.Text = models.Count > 0 ? L.T($"找到 {models.Count} 个模型，点一下就能选") : L.T("这个服务没有返回模型，可以手动填");
            }
            catch (AiException ex)
            {
                status.Foreground = Pixel.Red;
                status.Text = ex.Message;
            }
            finally
            {
                fetch.IsEnabled = true;
            }
        };

        test.Click += async (_, _) =>
        {
            Commit();
            test.IsEnabled = false;
            status.Foreground = Pixel.Muted;
            status.Text = L.T("正在测试…");
            try
            {
                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await AiService.TestAsync(Settings, _store.Keys, provider, cancel.Token);
                status.Foreground = Pixel.Green;
                status.Text = L.T($"连接成功，模型 {AiService.ModelOf(Settings, provider)} 可以用。");
            }
            catch (AiException ex)
            {
                status.Foreground = Pixel.Red;
                status.Text = ex.Message;
            }
            catch (OperationCanceledException)
            {
                status.Foreground = Pixel.Red;
                status.Text = L.T("60 秒没有回应，请检查网络或接口地址。");
            }
            finally
            {
                test.IsEnabled = true;
            }
        };

        return Commit;
    }

    private static void StoreOption(Dictionary<string, string> options, string id, string value)
    {
        value = value.Trim();
        if (value.Length == 0) options.Remove(id);
        else options[id] = value;
    }
}
