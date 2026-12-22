using System;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Abstractions.Services.NotificationProviders;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Models.Notification;
using PigaibangShout.Models;

namespace PigaibangShout.Services;

/// <summary>
/// 批改邦喊话的处理入口：把内容交给主界面文本组件，必要时再补一个原生提醒。
/// </summary>
[NotificationProviderInfo(
    "3C7D2A1E-6B4F-4C8A-9E2B-5F1D7A3C9B60",
    "批改邦喊话",
    "\ue7f4",
    "接收批改邦「教室远程喊话」，在 ClassIsland 主界面上显示喊话内容。")]
public class ShoutNotificationProvider : NotificationProviderBase
{
    public static ShoutNotificationProvider? Instance { get; private set; }

    private readonly PluginSettings _settings;
    private readonly ComponentInjector _injector;

    public ShoutNotificationProvider(PluginSettings settings, IComponentsService components)
    {
        Instance = this;
        _settings = settings;
        _injector = new ComponentInjector(components);
        PluginLog.Write("喊话处理入口已创建");

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _injector.Start();
            }
            catch (Exception ex)
            {
                PluginLog.Write("启动组件注入失败：" + ex);
            }
        });
    }

    public void ShowShout(ShoutPayload payload, int durationMs, bool permanent = false)
    {
        var stay = permanent
            ? TimeSpan.MaxValue
            : TimeSpan.FromMilliseconds(Math.Max(3000, durationMs));

        // 老师自定义了名字优先用它，没填就用批改邦推过来的默认用户名。
        var sender = string.IsNullOrWhiteSpace(_settings.SenderName)
            ? payload.SenderName
            : _settings.SenderName.Trim();

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (_settings.ShowTextComponent)
                {
                    // 组件可能被主界面重载弄丢了，这里顺手补一次。
                    _injector.TryEnsure();
                    ShoutTextBus.Publish(payload.Message, sender, stay, permanent);
                }

                if (_settings.AlsoShowNativeNotification)
                {
                    var maskText = string.IsNullOrWhiteSpace(sender)
                        ? "教室喊话"
                        : $"教室喊话 · {sender}";

                    ShowNotification(new NotificationRequest
                    {
                        MaskContent = NotificationContent.CreateSimpleTextContent(maskText, c =>
                        {
                            c.Duration = TimeSpan.FromSeconds(4);
                            c.SpeechContent = maskText;
                        }),
                        OverlayContent = NotificationContent.CreateSimpleTextContent(payload.Message, c =>
                        {
                            // 长期喊话的遮罩不要一直糊在屏幕上，主界面组件会一直保留。
                            c.Duration = permanent ? TimeSpan.FromSeconds(8) : stay;
                            c.SpeechContent = payload.Message;
                        })
                    });
                }
            }
            catch (Exception ex)
            {
                PluginLog.Write("显示喊话失败：" + ex);
            }
        });
    }
}
