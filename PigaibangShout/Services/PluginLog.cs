using System;
using System.IO;
using System.Text;

namespace PigaibangShout.Services;

/// <summary>简单的日志，写到插件配置目录下的 log.txt，方便排查。</summary>
public static class PluginLog
{
    private static string _path = Path.Combine(AppContext.BaseDirectory, "PigaibangShout.log");
    private static readonly object Gate = new();

    public static void Init(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            _path = Path.Combine(folder, "log.txt");
        }
        catch
        {
            // 忽略
        }
    }

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
                File.AppendAllText(_path, line, Encoding.UTF8);
            }
        }
        catch
        {
            // 忽略
        }
    }
}
