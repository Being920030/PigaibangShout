using System;
using System.Collections.Generic;

namespace PigaibangShout.Services;

/// <summary>
/// 喊话文本的中转：谁来喊话都先丢这里，再由所有活着的「喊话文本」组件自己去显示。
/// 这样即使组件是后来才被加到主界面上的，也能拿到当前这条还在有效期内的喊话。
/// </summary>
public static class ShoutTextBus
{
    private sealed class ActiveShout
    {
        public string Message = "";
        public string Sender = "";
        public DateTime ExpireAt;
    }

    private static readonly object Gate = new();
    private static readonly List<WeakReference<ShoutTextComponentRef>> RefList = new();
    private static ActiveShout? _active;

    /// <summary>喊话内容变化时触发（参数为正文、发送人、剩余时间）。</summary>
    public static event Action<string, string, TimeSpan>? ShoutUpdated;

    /// <summary>发布一条喊话，duration 为它在界面上停留的时间。</summary>
    public static void Publish(string message, string sender, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var active = new ActiveShout
        {
            Message = message,
            Sender = sender ?? "",
            ExpireAt = DateTime.Now + duration
        };

        lock (Gate)
        {
            _active = active;
        }

        PluginLog.Write($"喊话文本已发布，停留 {duration.TotalSeconds:0.#} 秒");
        ShoutUpdated?.Invoke(message, sender ?? "", duration);
    }

    /// <summary>取当前仍未过期的喊话。</summary>
    public static bool TryGetActive(out string message, out string sender, out TimeSpan remaining)
    {
        message = "";
        sender = "";
        remaining = TimeSpan.Zero;

        lock (Gate)
        {
            if (_active == null)
            {
                return false;
            }

            var left = _active.ExpireAt - DateTime.Now;
            if (left <= TimeSpan.Zero)
            {
                _active = null;
                return false;
            }

            message = _active.Message;
            sender = _active.Sender;
            remaining = left;
            return true;
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            _active = null;
        }
    }

    internal static void Track(ShoutTextComponentRef reference)
    {
        lock (Gate)
        {
            RefList.RemoveAll(r => !r.TryGetTarget(out _));
            RefList.Add(new WeakReference<ShoutTextComponentRef>(reference));
        }
    }
}

/// <summary>组件实现的接口，避免总线直接依赖 Avalonia 控件类型。</summary>
public interface ShoutTextComponentRef
{
    void ShowShout(string message, string sender, TimeSpan duration);
    void HideShout();
}
