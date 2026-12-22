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
        /// <summary>老师选了「长时间保留」：不按秒数过期，一直显示到关机。</summary>
        public bool Permanent;
    }

    private static readonly object Gate = new();
    private static readonly List<WeakReference<ShoutTextComponentRef>> RefList = new();
    private static ActiveShout? _active;

    /// <summary>喊话内容变化时触发（参数为正文、发送人、剩余时间、是否长期保留）。</summary>
    public static event Action<string, string, TimeSpan, bool>? ShoutUpdated;

    /// <summary>喊话被清除时触发，组件据此恢复空闲态。</summary>
    public static event Action? ShoutCleared;

    /// <summary>发布一条喊话，duration 为它在界面上停留的时间；permanent 表示长期保留到关机。</summary>
    public static void Publish(string message, string sender, TimeSpan duration, bool permanent = false)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var active = new ActiveShout
        {
            Message = message,
            Sender = sender ?? "",
            ExpireAt = permanent ? DateTime.MaxValue : DateTime.Now + duration,
            Permanent = permanent
        };

        lock (Gate)
        {
            _active = active;
        }

        if (permanent)
        {
            LongShoutStore.Save(message, sender ?? "");
            PluginLog.Write($"长期喊话已发布，一直保留到关机：{message}");
        }
        else
        {
            // 新的普通喊话自然接管长期喊话，磁盘里的记录也要清掉。
            LongShoutStore.Clear();
            PluginLog.Write($"喊话文本已发布，停留 {duration.TotalSeconds:0.#} 秒");
        }

        ShoutUpdated?.Invoke(message, sender ?? "", duration, permanent);
    }

    /// <summary>取当前仍未过期的喊话。</summary>
    public static bool TryGetActive(out string message, out string sender, out TimeSpan remaining,
        out bool permanent)
    {
        message = "";
        sender = "";
        remaining = TimeSpan.Zero;
        permanent = false;

        lock (Gate)
        {
            if (_active == null)
            {
                return false;
            }

            if (_active.Permanent)
            {
                message = _active.Message;
                sender = _active.Sender;
                remaining = TimeSpan.MaxValue;
                permanent = true;
                return true;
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

    public static bool TryGetActive(out string message, out string sender, out TimeSpan remaining)
        => TryGetActive(out message, out sender, out remaining, out _);

    /// <summary>清掉当前喊话（设置页「清除长期喊话」用）。</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            _active = null;
        }

        LongShoutStore.Clear();
        ShoutCleared?.Invoke();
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
    void ShowShout(string message, string sender, TimeSpan duration, bool permanent);
    void HideShout();
}
