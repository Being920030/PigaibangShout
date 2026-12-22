using System;
using System.IO;
using System.Text.Json;

namespace PigaibangShout.Services;

/// <summary>
/// 把「长时间保留」的喊话写进磁盘：ClassIsland 重启后还能接着显示，
/// 只有电脑关机（开机时间变了）或收到新喊话才会清掉。
/// </summary>
public static class LongShoutStore
{
    private sealed class Record
    {
        public string Message { get; set; } = "";
        public string Sender { get; set; } = "";
        public string BootTime { get; set; } = "";
        public string SavedAt { get; set; } = "";
    }

    private static string _file = "";

    public static void Init(string configFolder)
    {
        try
        {
            Directory.CreateDirectory(configFolder);
            _file = Path.Combine(configFolder, "long-shout.json");
        }
        catch
        {
            _file = "";
        }
    }

    /// <summary>本次开机的时刻（TickCount64 是开机以来的毫秒数）。</summary>
    private static DateTime BootTime() => DateTime.Now.AddMilliseconds(-Environment.TickCount64);

    public static void Save(string message, string sender)
    {
        try
        {
            if (string.IsNullOrEmpty(_file) || string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            var record = new Record
            {
                Message = message,
                Sender = sender ?? "",
                BootTime = BootTime().ToString("O"),
                SavedAt = DateTime.Now.ToString("O")
            };
            File.WriteAllText(_file, JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            PluginLog.Write("保存长期喊话失败：" + ex.Message);
        }
    }

    /// <summary>还原上次的长期喊话；中间关过机（开机时间对不上）就直接丢掉。</summary>
    public static bool TryRestore(out string message, out string sender)
    {
        message = "";
        sender = "";

        try
        {
            if (string.IsNullOrEmpty(_file) || !File.Exists(_file))
            {
                return false;
            }

            var record = JsonSerializer.Deserialize<Record>(File.ReadAllText(_file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (record == null || string.IsNullOrWhiteSpace(record.Message))
            {
                return false;
            }

            if (!DateTime.TryParse(record.BootTime, out var boot))
            {
                return false;
            }

            if ((DateTime.Now - boot).Duration() > TimeSpan.FromMinutes(2))
            {
                PluginLog.Write("上次的长期喊话来自更早一次开机，已按关机清除");
                Clear();
                return false;
            }

            message = record.Message;
            sender = record.Sender;
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Write("读取长期喊话失败：" + ex.Message);
            return false;
        }
    }

    public static void Clear()
    {
        try
        {
            if (!string.IsNullOrEmpty(_file) && File.Exists(_file))
            {
                File.Delete(_file);
            }
        }
        catch
        {
            // 忽略
        }
    }
}
