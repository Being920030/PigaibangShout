using System;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Controls;
using ClassIsland.Core.Icons;
using PigaibangShout.Models;
using PigaibangShout.Services;

namespace PigaibangShout.Controls;

/// <summary>
/// 主界面上的「喊话文本」组件：空闲时显示「无通知」，批改邦来喊话时换成黑色文字（无底色）显示正文，
/// 停留一段时间后自动恢复成空闲态。
/// </summary>
[ComponentInfo(
    ShoutComponentIds.ComponentId,
    "批改邦喊话",
    "\ue7f4",
    "显示批改邦「教室远程喊话」的内容。空闲时显示「无通知」，有喊话时以黑色文字（无底色）显示正文，开头红黄交替闪烁，停留一段时间后恢复。")]
public class ShoutTextComponent : ComponentBase<ShoutTextSettings>, ShoutTextComponentRef
{
    private static readonly IBrush ActiveForeground = new SolidColorBrush(Color.Parse("#FF1F1F1F"));
    private static readonly IBrush AlertForeground = new SolidColorBrush(Color.Parse("#FFFFC107"));
    private static readonly IBrush IdleForeground = new SolidColorBrush(Color.Parse("#FF9AA0A6"));
    private static readonly IBrush FlashRed = new SolidColorBrush(Color.Parse("#FFE53935"));
    private static readonly IBrush FlashYellow = new SolidColorBrush(Color.Parse("#FFFFC107"));

    private readonly IconText _alertIcon;
    private readonly TextBlock _badge;
    private readonly TextBlock _message;
    private readonly StackPanel _content;
    private readonly Border _container;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _classWatch;
    private readonly DispatcherTimer _flashTimer;
    private bool _showing;
    private bool _flashPhase;
    private DateTime _flashUntil;
    private bool _holdThroughBreak;
    private DateTime _holdDeadline;
    /// <summary>老师选了「长时间保留」：不自动消失、上课也不清除，一直留到关机。</summary>
    private bool _permanent;

    public ShoutTextComponent()
    {
        // 直接用 ClassIsland 自带的 Fluent 图标（三角感叹号）
        _alertIcon = new IconText
        {
            Glyph = FluentIcons.WarningFilled,
            FontSize = 17,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = AlertForeground,
            IsVisible = false
        };

        _badge = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 16,
            Opacity = 0.85,
            Margin = new Thickness(0, 0, 10, 0),
            IsVisible = false
        };

        _message = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 22,
            FontWeight = FontWeight.SemiBold,
            MaxWidth = 820,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        _content.Children.Add(_alertIcon);
        _content.Children.Add(_badge);
        _content.Children.Add(_message);

        _container = new Border
        {
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(8),
            Child = _content
        };

        Content = _container;

        _timer = new DispatcherTimer();
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            HideShout();
        };

        // 刚出现时红色闪烁
        _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _flashTimer.Tick += (_, _) =>
        {
            if (DateTime.Now >= _flashUntil)
            {
                StopFlash();
                return;
            }

            _flashPhase = !_flashPhase;
            ApplyFlashPhase();
        };

        // 上课后把还挂在主界面上的通知清掉
        _classWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _classWatch.Tick += (_, _) =>
        {
            if (!_showing || _permanent)
            {
                // 长期保留的喊话不受上课/下课影响。
                return;
            }

            if (_holdThroughBreak)
            {
                if (ClassStateProbe.IsOnClass() || DateTime.Now >= _holdDeadline)
                {
                    PluginLog.Write("下课期间的喊话已到上课（或到保持上限），收起通知");
                    HideShout();
                }
                return;
            }

            if (PluginSettings.Current.ClearOnClass && ClassStateProbe.IsOnClass())
            {
                PluginLog.Write("已进入上课状态，按设置清除喊话通知");
                HideShout();
            }
        };

        ApplyIdle();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ShoutTextBus.ShoutUpdated += OnShoutUpdated;
        ShoutTextBus.ShoutCleared += OnShoutCleared;
        _classWatch.Start();
        PluginLog.Write("喊话文本组件已挂到主界面");

        if (ShoutTextBus.TryGetActive(out var message, out var sender, out var remaining, out var permanent))
        {
            ShowShout(message, sender, remaining, permanent);
        }
        else if (LongShoutStore.TryRestore(out var keptMessage, out var keptSender))
        {
            // ClassIsland 重启过、但电脑没关机：把长期喊话接回来。
            PluginLog.Write("恢复上次长期保留的喊话：" + keptMessage);
            ShowShout(keptMessage, keptSender, TimeSpan.MaxValue, true);
        }
        else
        {
            ApplyIdle();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ShoutTextBus.ShoutUpdated -= OnShoutUpdated;
        ShoutTextBus.ShoutCleared -= OnShoutCleared;
        _timer.Stop();
        _classWatch.Stop();
    }

    private void OnShoutCleared()
    {
        Dispatcher.UIThread.Post(HideShout);
    }

    private void OnShoutUpdated(string message, string sender, TimeSpan duration, bool permanent)
    {
        Dispatcher.UIThread.Post(() => ShowShout(message, sender, duration, permanent));
    }

    public void ShowShout(string message, string sender, TimeSpan duration, bool permanent)
    {
        try
        {
            // 长期保留的喊话上课期间也要显示，不按 ClearOnClass 丢掉。
            if (!permanent && PluginSettings.Current.ClearOnClass && ClassStateProbe.IsOnClass())
            {
                PluginLog.Write("当前在上课，按设置不显示这条喊话");
                ApplyIdle();
                return;
            }

            var options = PluginSettings.Current;
            var showSender = options.ShowSender;
            var fontSize = options.FontSize;

            _container.IsVisible = true;
            // 不要黄底，只留黄字。
            _container.Background = Brushes.Transparent;
            _container.Padding = new Thickness(0);
            _alertIcon.IsVisible = true;

            _message.Text = message;
            _message.FontSize = fontSize > 0 ? fontSize : 22;
            _message.FontWeight = FontWeight.SemiBold;
            _message.Foreground = ActiveForeground;

            // 老师自定义了名字就固定用它，没填才用批改邦里的默认用户名。
            var displayName = string.IsNullOrWhiteSpace(options.SenderName) ? sender : options.SenderName.Trim();

            if (showSender && !string.IsNullOrWhiteSpace(displayName))
            {
                _badge.Text = $"{displayName}：";
                _badge.Foreground = ActiveForeground;
                _badge.IsVisible = true;
            }
            else
            {
                _badge.IsVisible = false;
            }

            _showing = true;
            _permanent = permanent;
            _timer.Stop();

            if (permanent)
            {
                // 长期保留：不设倒计时，也不采用「下课时挂到上课」的逻辑，一直显示到关机。
                _holdThroughBreak = false;
                _holdDeadline = DateTime.MaxValue;
                PluginLog.Write("长期喊话：一直保留到关机（不受上下课影响）");
            }
            else
            {
                // 下课期间收到的喊话：不按秒数倒计时，一直挂到上课。
                _holdThroughBreak = options.HoldThroughBreak && ClassStateProbe.IsBreaking();
                if (_holdThroughBreak)
                {
                    _timer.Stop();
                    _holdDeadline = DateTime.Now.AddMinutes(30);
                    PluginLog.Write("当前是下课时间，这条喊话会一直显示到上课");
                }
                else
                {
                    var stay = duration;
                    if (options.AlwaysUseOwnDuration || stay <= TimeSpan.Zero)
                    {
                        var seconds = options.DefaultDurationSeconds;
                        stay = TimeSpan.FromSeconds(seconds > 0 ? seconds : 30);
                    }

                    _holdDeadline = DateTime.MaxValue;
                    _timer.Interval = stay;
                    _timer.Start();
                }
            }

            if (options.FlashOnStart)
            {
                StartFlash(options.FlashSeconds);
            }
            else
            {
                StopFlash();
            }
        }
        catch (Exception ex)
        {
            PluginLog.Write("喊话文本显示失败：" + ex.Message);
        }
    }

    public void HideShout()
    {
        try
        {
            _showing = false;
            _permanent = false;
            _holdThroughBreak = false;
            _timer.Stop();
            StopFlash();
            _badge.Text = "";
            _badge.IsVisible = false;
            ApplyIdle();
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>开头若干秒让文字在红色和正常色之间闪。</summary>
    private void StartFlash(int seconds)
    {
        _flashTimer.Stop();
        _flashPhase = false;
        ApplyFlashPhase();

        if (seconds <= 0)
        {
            return;
        }

        _flashUntil = DateTime.Now.AddSeconds(seconds);
        _flashTimer.Start();
    }

    private void StopFlash()
    {
        if (_flashTimer.IsEnabled)
        {
            _flashTimer.Stop();
        }

        _flashPhase = false;
        _message.Foreground = ActiveForeground;
        _badge.Foreground = ActiveForeground;
        _alertIcon.Foreground = AlertForeground;
    }

    private void ApplyFlashPhase()
    {
        if (!_showing)
        {
            return;
        }

        // 闪烁期间在红色和黄色之间来回切，闪完才回到正常黑字。
        if (_flashPhase)
        {
            _message.Foreground = FlashRed;
            _badge.Foreground = FlashRed;
            _alertIcon.Foreground = FlashRed;
        }
        else
        {
            _message.Foreground = FlashYellow;
            _badge.Foreground = FlashYellow;
            _alertIcon.Foreground = FlashYellow;
        }
    }

    /// <summary>空闲态：没有感叹号、没有黄底，只留一行浅灰的「无通知」。</summary>
    private void ApplyIdle()
    {
        _showing = false;
        _permanent = false;
        _holdThroughBreak = false;
        if (_flashTimer.IsEnabled)
        {
            _flashTimer.Stop();
        }

        _alertIcon.IsVisible = false;
        _alertIcon.Foreground = AlertForeground;
        _badge.IsVisible = false;
        _badge.Foreground = ActiveForeground;
        _message.Text = "无通知";
        _message.FontSize = 16;
        _message.FontWeight = FontWeight.Normal;
        _message.Foreground = IdleForeground;
        _container.Background = Brushes.Transparent;
        _container.Padding = new Thickness(0);
        _container.IsVisible = !PluginSettings.Current.HideWhenIdle;
    }
}

/// <summary>组件标识。</summary>
public static class ShoutComponentIds
{
    public const string ComponentId = "5B1E7C40-2A93-4D88-9F16-7C3A5E9B24D1";
}

/// <summary>
/// 用反射问 ClassIsland「现在是不是在上课」，避免和主程序的版本强绑定。
/// 对应 <c>ILessonsService.CurrentState == TimeState.OnClass</c>。
/// </summary>
internal static class ClassStateProbe
{
    private static readonly Lazy<(object? Service, PropertyInfo? State)> Probe = new(Resolve, true);

    private static (object?, PropertyInfo?) Resolve()
    {
        try
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            var main = assemblies.FirstOrDefault(a => a.GetName().Name == "ClassIsland");
            var core = assemblies.FirstOrDefault(a => a.GetName().Name == "ClassIsland.Core");
            if (main == null || core == null)
            {
                return (null, null);
            }

            var appType = main.GetType("ClassIsland.App");
            var getService = appType?.GetMethod("GetService", BindingFlags.Public | BindingFlags.Static);
            var serviceType = core.GetType("ClassIsland.Core.Abstractions.Services.ILessonsService");
            if (getService == null || serviceType == null)
            {
                return (null, null);
            }

            var service = getService.MakeGenericMethod(serviceType).Invoke(null, null);
            return (service, serviceType.GetProperty("CurrentState"));
        }
        catch (Exception ex)
        {
            PluginLog.Write("获取课表服务失败：" + ex.Message);
            return (null, null);
        }
    }

    public static bool IsOnClass() => IsState("OnClass");

    public static bool IsBreaking() => IsState("Breaking");

    private static bool IsState(string stateName)
    {
        try
        {
            var (service, stateProperty) = Probe.Value;
            if (service == null || stateProperty == null)
            {
                return false;
            }

            var state = stateProperty.GetValue(service);
            return state != null && string.Equals(state.ToString(), stateName, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}

