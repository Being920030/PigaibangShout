using System;
using System.Linq;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Models.Components;
using PigaibangShout.Controls;
using PigaibangShout.Models;

namespace PigaibangShout.Services;

/// <summary>
/// 负责把「批改邦喊话」组件塞进 ClassIsland 主界面的组件行里。
/// 主界面布局是后加载的，所以这里用定时器反复确认，直到组件存在为止。
/// </summary>
public sealed class ComponentInjector
{
    private readonly IComponentsService _components;
    private readonly DispatcherTimer _timer;
    private bool _loggedReady;

    public ComponentInjector(IComponentsService components)
    {
        _components = components;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => TryEnsure();
    }

    /// <summary>开始尝试注入组件（需要在 UI 线程调用）。</summary>
    public void Start()
    {
        TryEnsure();
        _timer.Start();
    }

    /// <summary>确保组件在主界面里；返回是否已经就位。</summary>
    public bool TryEnsure()
    {
        try
        {
            var profile = _components.CurrentComponents;
            if (profile?.Lines == null || profile.Lines.Count == 0)
            {
                return false;
            }

            if (FindExisting(profile) != null)
            {
                if (!_loggedReady)
                {
                    _loggedReady = true;
                    PluginLog.Write("主界面里已有喊话组件");
                }

                _timer.Stop();
                return true;
            }

            var line = profile.Lines.FirstOrDefault(l => l.IsVisible) ?? profile.Lines[0];
            var settings = new ComponentSettings
            {
                Id = ShoutComponentIds.ComponentId,
                NameCache = "批改邦喊话",
                Settings = new ShoutTextSettings()
            };

            var index = Math.Clamp(1, 0, line.Children.Count);
            line.Children.Insert(index, settings);
            PluginLog.Write($"已把喊话组件插入主界面（第 {profile.Lines.IndexOf(line) + 1} 行，第 {index + 1} 个）");
            _loggedReady = true;
            _timer.Stop();
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Write("插入喊话组件失败：" + ex.Message);
            return false;
        }
    }

    private static ComponentSettings? FindExisting(ComponentProfile profile)
    {
        foreach (var line in profile.Lines)
        {
            foreach (var child in line.Children)
            {
                if (string.Equals(child.Id, ShoutComponentIds.ComponentId, StringComparison.OrdinalIgnoreCase))
                {
                    return child;
                }
            }
        }

        return null;
    }
}
