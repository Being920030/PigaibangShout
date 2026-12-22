using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using PigaibangShout.Models;
using PigaibangShout.Services;

namespace PigaibangShout.Views;

/// <summary>
/// 插件设置页：喊话显示相关的全部开关都在这里，改完即时保存到 settings.json 并生效。
/// </summary>
[SettingsPageInfo(
    "doubao.pigaibang.shout.settings",
    "批改邦喊话",
    "\ue7f4",
    "\ue7f4",
    SettingsPageCategory.External)]
public class ShoutSettingsPage : SettingsPageBase
{
    private static readonly IBrush Divider = new SolidColorBrush(Color.Parse("#22808080"));
    private bool _loading;

    public ShoutSettingsPage()
    {
        var settings = PluginSettings.Current;
        _loading = true;

        var root = new StackPanel
        {
            Spacing = 0,
            Margin = new Thickness(20, 14, 0, 24),
            MaxWidth = 900,
            HorizontalAlignment = HorizontalAlignment.Left
        };

        root.Children.Add(new TextBlock
        {
            Text = "批改邦喊话",
            FontSize = 24,
            FontWeight = FontWeight.SemiBold
        });
        root.Children.Add(new TextBlock
        {
            Text = "老师用批改邦发「教室远程喊话」时，ClassIsland 主界面会显示一段黑色喊话文字（无底色），开头在红色和黄色之间交替闪烁。下面控制它显示成什么样。",
            FontSize = 13,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 8)
        });

        root.Children.Add(SectionTitle("显示"));

        var duration = new NumericUpDown
        {
            Minimum = 3,
            Maximum = 600,
            Increment = 1,
            FormatString = "0",
            Value = settings.DefaultDurationSeconds,
            Width = 150
        };
        duration.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            settings.DefaultDurationSeconds = (int)(e.NewValue ?? 30);
            settings.Save();
        };
        root.Children.Add(Row("显示时间（秒）",
            "喊话在主界面停留多久，默认 30 秒。插件配置里的最长显示时间仍是硬上限。", duration));

        var fontSize = new NumericUpDown
        {
            Minimum = 10,
            Maximum = 60,
            Increment = 1,
            FormatString = "0",
            Value = (decimal)settings.FontSize,
            Width = 150
        };
        fontSize.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            settings.FontSize = (double)(e.NewValue ?? 22);
            settings.Save();
        };
        root.Children.Add(Row("字体大小", "喊话正文的字号，默认 22。", fontSize));

        root.Children.Add(Row("显示发送人", "在正文前面显示发喊话的老师名字，例如「王老师：」。",
            Toggle(settings.ShowSender, v => { settings.ShowSender = v; settings.Save(); })));

        // ── 自定义老师名字：可多个，用「＋」增加 ──
        settings.Normalize();

        var namePanel = new StackPanel { Spacing = 8, Width = 360 };
        var pickCombo = new ComboBox { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
        var listPanel = new StackPanel { Spacing = 6 };
        var addingToggled = false;
        var buildingList = false;

        void RefreshChoices()
        {
            addingToggled = true;
            var items = new System.Collections.Generic.List<string> { "使用批改邦用户名（不拼接）" };
            for (var i = 0; i < settings.SenderNames.Count; i++)
            {
                var text = (settings.SenderNames[i] ?? "").Trim();
                items.Add("名字 " + (i + 1) + "：" + (text.Length == 0 ? "(未填写)" : text));
            }

            pickCombo.ItemsSource = items;
            pickCombo.SelectedIndex = settings.SenderNameIndex + 1;
            addingToggled = false;
        }

        void RebuildNames()
        {
            buildingList = true;
            listPanel.Children.Clear();
            if (settings.SenderNames.Count == 0)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = "还没有自定义名字，点下面「＋」添加。",
                    FontSize = 12,
                    Opacity = 0.6
                });
            }

            for (var i = 0; i < settings.SenderNames.Count; i++)
            {
                var idx = i;
                var line = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };

                var box = new TextBox
                {
                    Width = 268,
                    Text = settings.SenderNames[idx] ?? "",
                    Watermark = "例如：老师"
                };
                box.TextChanged += (_, _) =>
                {
                    if (buildingList || idx >= settings.SenderNames.Count)
                    {
                        return;
                    }

                    settings.SenderNames[idx] = box.Text ?? "";
                    settings.Save();
                };

                var remove = new Button
                {
                    Content = "×",
                    Width = 34,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center
                };
                remove.Click += (_, _) =>
                {
                    if (idx >= settings.SenderNames.Count)
                    {
                        return;
                    }

                    settings.SenderNames.RemoveAt(idx);
                    if (settings.SenderNameIndex == idx)
                    {
                        settings.SenderNameIndex = -1;
                    }
                    else if (settings.SenderNameIndex > idx)
                    {
                        settings.SenderNameIndex--;
                    }

                    settings.Normalize();
                    settings.Save();
                    RebuildNames();
                    RefreshChoices();
                };

                line.Children.Add(box);
                line.Children.Add(remove);
                listPanel.Children.Add(line);
            }

            var addButton = new Button
            {
                Content = "＋ 添加名字",
                Padding = new Thickness(14, 6),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            addButton.Click += (_, _) =>
            {
                settings.SenderNames.Add("");
                if (settings.SenderNameIndex < 0)
                {
                    settings.SenderNameIndex = settings.SenderNames.Count - 1;
                }

                settings.Save();
                RebuildNames();
                RefreshChoices();
            };
            listPanel.Children.Add(addButton);
            buildingList = false;
        }

        pickCombo.SelectionChanged += (_, _) =>
        {
            if (addingToggled)
            {
                return;
            }

            settings.SenderNameIndex = pickCombo.SelectedIndex - 1;
            settings.Save();
        };

        RebuildNames();
        RefreshChoices();

        namePanel.Children.Add(new TextBlock
        {
            Text = "显示时用哪一个：",
            FontSize = 12,
            Opacity = 0.62
        });
        namePanel.Children.Add(pickCombo);
        namePanel.Children.Add(listPanel);

        root.Children.Add(Row("自定义老师名字",
            "可以加多个名字，点「＋」增加；上面的下拉框选当前用哪个，或选「使用批改邦用户名」。",
            namePanel));

        var senderMode = new ComboBox
        {
            Width = 220,
            ItemsSource = new System.Collections.Generic.List<string>
            {
                "批改邦用户名 + 自定义名字",
                "只显示自定义名字",
                "只显示批改邦用户名"
            },
            SelectedIndex = settings.SenderNameMode
        };
        senderMode.SelectionChanged += (_, _) =>
        {
            if (_loading || senderMode.SelectedIndex < 0)
            {
                return;
            }

            settings.SenderNameMode = senderMode.SelectedIndex;
            settings.Save();
        };
        root.Children.Add(Row("名字显示方式",
            "默认把批改邦用户名和自定义名字拼起来，例如用户名「王」+「老师」＝「王老师」。",
            senderMode));

        root.Children.Add(Row("空闲时隐藏组件", "关闭时没有喊话会显示一行浅灰的「无通知」；打开则整段不显示。",
            Toggle(settings.HideWhenIdle, v => { settings.HideWhenIdle = v; settings.Save(); })));

        root.Children.Add(Row("固定使用上面的显示时间",
            "关闭时优先用老师发喊话时选的时长，没带时长才用上面的秒数；打开则一律按上面的秒数显示。",
            Toggle(settings.AlwaysUseOwnDuration, v => { settings.AlwaysUseOwnDuration = v; settings.Save(); })));

        root.Children.Add(Row("上课时消除通知",
            "打开后上课期间不收新喊话，已经在显示的也会立刻收掉；下课自动恢复。",
            Toggle(settings.ClearOnClass, v => { settings.ClearOnClass = v; settings.Save(); })));

        root.Children.Add(Row("下课时一直显示到上课",
            "下课时收到的喊话不再按秒数倒计时，一直挂在主界面，等上课才收起（最多保持 30 分钟）。",
            Toggle(settings.HoldThroughBreak, v => { settings.HoldThroughBreak = v; settings.Save(); })));

        root.Children.Add(Row("开头红黄交错闪烁",
            "喊话刚出现时文字在红色和黄色之间来回闪，闪完回到正常黑字，更容易被注意到。",
            Toggle(settings.FlashOnStart, v => { settings.FlashOnStart = v; settings.Save(); })));

        var flashSeconds = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 30,
            Increment = 1,
            FormatString = "0",
            Value = settings.FlashSeconds,
            Width = 150
        };
        flashSeconds.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            settings.FlashSeconds = (int)(e.NewValue ?? 6);
            settings.Save();
        };
        root.Children.Add(Row("闪烁时长（秒）",
            "红黄交错闪烁持续多久，默认 6 秒；填 0 表示不闪。", flashSeconds));

        root.Children.Add(SectionTitle("接收"));

        var port = new NumericUpDown
        {
            Minimum = 1024,
            Maximum = 65535,
            Increment = 1,
            FormatString = "0",
            Value = settings.Port,
            Width = 150
        };
        port.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            settings.Port = (int)(e.NewValue ?? 52100);
            settings.Save();
            PluginLog.Write("监听端口改为 " + settings.Port + "，重启 ClassIsland 生效；批改邦补丁要用同一端口重打。");
        };
        root.Children.Add(Row("监听端口",
            "默认 52100，必须和批改邦补丁里的端口一致。改了要重启 ClassIsland 并重打补丁。", port));

        var maxDuration = new NumericUpDown
        {
            Minimum = 5,
            Maximum = 3600,
            Increment = 5,
            FormatString = "0",
            Value = settings.MaxDurationSeconds,
            Width = 150
        };
        maxDuration.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            settings.MaxDurationSeconds = (int)(e.NewValue ?? 120);
            settings.Save();
        };
        root.Children.Add(Row("最长显示时间（秒）",
            "老师选「长时间显示」时的上限，默认 120 秒。", maxDuration));

        var longThreshold = new NumericUpDown
        {
            Minimum = 60,
            Maximum = 3600,
            Increment = 30,
            FormatString = "0",
            Value = settings.LongShoutThresholdSeconds,
            Width = 150
        };
        longThreshold.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            settings.LongShoutThresholdSeconds = (int)(e.NewValue ?? 300);
            settings.Save();
        };
        root.Children.Add(Row("长期保留阈值（秒）",
            "批改邦给的时长达到这个秒数就当作「长时间保留」：不自动消失、上课也不清除，一直留到关机（默认 300 秒，正好是批改邦页面的时长上限）。",
            longThreshold));

        var clearLongButton = new Button
        {
            Content = "清除长期喊话",
            Padding = new Thickness(16, 6),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        clearLongButton.Click += (_, _) =>
        {
            ShoutTextBus.Clear();
            PluginLog.Write("已手动清除长期喊话");
        };
        root.Children.Add(Row("清除长期喊话",
            "点这里立刻收掉主界面上的喊话并删掉磁盘记录；关机、老师发新喊话时也会自动清掉。",
            clearLongButton));

        root.Children.Add(Row("抑制批改邦自己的弹窗",
            "ClassIsland 显示喊话时，让批改邦不再弹它自己的桌面窗口。",
            Toggle(settings.SuppressDesktopPopup, v => { settings.SuppressDesktopPopup = v; settings.Save(); })));

        root.Children.Add(SectionTitle("自检"));

        var result = new TextBlock
        {
            Text = "",
            FontSize = 13,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var testButton = new Button
        {
            Content = "发送一条测试喊话",
            Padding = new Thickness(16, 6),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        testButton.Click += async (_, _) =>
        {
            result.Text = "发送中…";
            var (ok, detail) = await SendTestAsync(settings);
            result.Text = ok
                ? "已送达插件接口：" + detail + "（主界面应出现测试喊话，按设置的时间停留）"
                : "失败：" + detail + "（确认 ClassIsland 里插件已加载、端口没被占用）";
        };

        root.Children.Add(Row("测试", "不经过批改邦，直接打一次本地接口，验证插件这一侧是否正常。", testButton));
        root.Children.Add(result);

        _loading = false;
        Content = new ScrollViewer
        {
            Content = root,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
    }

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 17,
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(0, 20, 0, 4)
    };

    private static Border Row(string title, string description, Control right)
    {
        var left = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center
        };
        left.Children.Add(new TextBlock { Text = title, FontSize = 15 });
        left.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 12,
            Opacity = 0.62,
            TextWrapping = TextWrapping.Wrap
        });

        right.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new Thickness(16, 0, 0, 0);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto")
        };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);

        return new Border
        {
            Child = grid,
            Padding = new Thickness(0, 12),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = Divider
        };
    }

    private static ToggleSwitch Toggle(bool value, Action<bool> onChanged)
    {
        // 用 ClassIsland 设置页里同款的开关（Avalonia ToggleSwitch 的 Fluent 样式）
        var state = value;
        var box = new ToggleSwitch
        {
            IsChecked = value,
            OnContent = null,
            OffContent = null,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0
        };
        // 只在用户真的改了状态时才写配置，避免控件初始化时把默认值覆盖掉
        box.IsCheckedChanged += (_, _) =>
        {
            var current = box.IsChecked == true;
            if (current == state)
            {
                return;
            }

            state = current;
            onChanged(current);
        };
        return box;
    }

    private static async Task<(bool Ok, string Detail)> SendTestAsync(PluginSettings settings)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            var body = "{\"id\":\"settings-test-" + DateTime.Now.Ticks + "\",\"message\":\"测试喊话：请各班把作业本交到讲台\"," +
                       "\"senderName\":\"测试\",\"durationMs\":" + settings.DefaultDurationSeconds * 1000 + "}";
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync("http://127.0.0.1:" + settings.Port + "/shout", content);
            var text = await response.Content.ReadAsStringAsync();
            return (response.IsSuccessStatusCode, text);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
