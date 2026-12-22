using System.IO;
using System.Text.Json;

namespace PigaibangShout.Models;

/// <summary>
/// 插件配置。首次运行时会在插件配置目录生成 settings.json。
/// </summary>
public sealed class PluginSettings
{
    private static string _configFolder = "";

    /// <summary>当前生效的配置（设置页改动后会直接替换）。</summary>
    public static PluginSettings Current { get; private set; } = new();

    /// <summary>本地接收喊话的端口，需与批改邦补丁里的端口一致。</summary>
    public int Port { get; set; } = 52100;

    /// <summary>喊话在主界面停留的秒数。</summary>
    public int DefaultDurationSeconds { get; set; } = 30;

    /// <summary>喊话最长显示秒数（老师设了“长时间显示”也不会超过这个值）。</summary>
    public int MaxDurationSeconds { get; set; } = 120;

    /// <summary>卡片强调色。</summary>
    public string AccentColor { get; set; } = "#F08300";

    /// <summary>为 true 时，ClassIsland 显示喊话的同时不再弹批改邦自己的桌面弹窗。</summary>
    public bool SuppressDesktopPopup { get; set; } = true;

    /// <summary>把喊话内容显示成主界面上的文本组件。</summary>
    public bool ShowTextComponent { get; set; } = true;

    /// <summary>是否额外用 ClassIsland 原生提醒（屏幕遮罩）再弹一次。</summary>
    public bool AlsoShowNativeNotification { get; set; } = false;

    /// <summary>正文前面是否显示发喊话的老师名字。</summary>
    public bool ShowSender { get; set; } = true;

    /// <summary>自定义老师名字，可以有多个（设置页用「＋」增加）。</summary>
    public System.Collections.Generic.List<string> SenderNames { get; set; } = new();

    /// <summary>当前使用第几个自定义名字（从 0 开始）；-1 表示不用自定义名字。</summary>
    public int SenderNameIndex { get; set; } = -1;

    /// <summary>名字显示方式：0 = 批改邦用户名 + 自定义名字（默认）；1 = 只显示自定义名字；2 = 只显示批改邦用户名。</summary>
    public int SenderNameMode { get; set; }

    /// <summary>旧版的单个自定义名字，只用于把老配置迁移到 SenderNames。</summary>
    public string SenderName { get; set; } = "";

    /// <summary>当前选中的自定义名字（没选或没填时返回空串）。</summary>
    public string CurrentSenderName =>
        SenderNameIndex >= 0 && SenderNameIndex < SenderNames.Count
            ? (SenderNames[SenderNameIndex] ?? "").Trim()
            : "";

    /// <summary>把批改邦用户名和自定义名字拼成最终显示的名字。</summary>
    public string BuildSender(string payloadSender)
    {
        var user = (payloadSender ?? "").Trim();
        var custom = CurrentSenderName;
        if (string.IsNullOrEmpty(custom))
        {
            return user;
        }

        return SenderNameMode switch
        {
            1 => custom,
            2 => user,
            _ => string.IsNullOrEmpty(user) ? custom : user + custom
        };
    }

    /// <summary>修正老配置、空值等不合法状态。</summary>
    public void Normalize()
    {
        SenderNames ??= new System.Collections.Generic.List<string>();
        if (SenderNames.Count == 0 && !string.IsNullOrWhiteSpace(SenderName))
        {
            SenderNames.Add(SenderName.Trim());
            SenderNameIndex = 0;
        }

        if (SenderNames.Count == 0)
        {
            SenderNameIndex = -1;
        }
        else if (SenderNameIndex < -1)
        {
            SenderNameIndex = -1;
        }
        else if (SenderNameIndex >= SenderNames.Count)
        {
            SenderNameIndex = SenderNames.Count - 1;
        }

        if (SenderNameMode < 0 || SenderNameMode > 2)
        {
            SenderNameMode = 0;
        }
    }

    /// <summary>达到这个秒数就算老师选的「长时间保留」：不按秒数自动消失、上课也不清除，一直留到关机。</summary>
    public int LongShoutThresholdSeconds { get; set; } = 300;

    /// <summary>喊话正文字号。</summary>
    public double FontSize { get; set; } = 22;

    /// <summary>没有喊话时是否把组件整个藏起来（默认不藏，显示一行「无通知」）。</summary>
    public bool HideWhenIdle { get; set; }

    /// <summary>忽略批改邦自带的时长，一律用 DefaultDurationSeconds。</summary>
    public bool AlwaysUseOwnDuration { get; set; }

    /// <summary>上课时是否不显示 / 清除喊话通知。</summary>
    public bool ClearOnClass { get; set; }

    /// <summary>下课时收到的喊话一直显示，直到上课才收起。</summary>
    public bool HoldThroughBreak { get; set; } = true;

    /// <summary>喊话刚出现时让文字变红闪烁，提醒注意。</summary>
    public bool FlashOnStart { get; set; } = true;

    /// <summary>红色闪烁持续的秒数。</summary>
    public int FlashSeconds { get; set; } = 6;

    public static PluginSettings Load(string configFolder)
    {
        _configFolder = configFolder;
        try
        {
            Directory.CreateDirectory(configFolder);
            var path = Path.Combine(configFolder, "settings.json");
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<PluginSettings>(File.ReadAllText(path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (loaded != null)
                {
                    loaded.Normalize();
                    Current = loaded;
                    return loaded;
                }
            }

            var defaults = new PluginSettings();
            File.WriteAllText(path, JsonSerializer.Serialize(defaults,
                new JsonSerializerOptions { WriteIndented = true }));
            Current = defaults;
            return defaults;
        }
        catch
        {
            Current = new PluginSettings();
            return Current;
        }
    }

    /// <summary>把当前值写回 settings.json。</summary>
    public void Save()
    {
        try
        {
            if (string.IsNullOrEmpty(_configFolder))
            {
                return;
            }

            Directory.CreateDirectory(_configFolder);
            File.WriteAllText(Path.Combine(_configFolder, "settings.json"),
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            Current = this;
        }
        catch (System.Exception ex)
        {
            Services.PluginLog.Write("保存设置失败：" + ex.Message);
        }
    }
}

/// <summary>一条喊话。</summary>
public sealed class ShoutPayload
{
    public string Id { get; set; } = "";
    public string Message { get; set; } = "";
    public string SenderName { get; set; } = "";
    public string ImageUrl { get; set; } = "";
    public int DurationMs { get; set; }
}
