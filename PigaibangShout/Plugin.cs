using System;
using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Extensions.Registry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PigaibangShout.Models;
using PigaibangShout.Services;

namespace PigaibangShout;

[PluginEntrance]
public class Plugin : PluginBase
{
    private static ShoutBridgeServer? _server;

    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        var configFolder = PluginConfigFolder;
        PluginLog.Init(configFolder);
        var settings = PluginSettings.Load(configFolder);
        LongShoutStore.Init(configFolder);
        PluginLog.Write($"插件初始化，端口 {settings.Port}");

        services.AddSingleton(settings);
        services.AddNotificationProvider<ShoutNotificationProvider>();
        services.AddComponent<Controls.ShoutTextComponent, Models.ShoutTextSettings>();
        services.AddSettingsPage<Views.ShoutSettingsPage>();

        try
        {
            _server?.Stop();
            _server = new ShoutBridgeServer(settings);
            _server.Start();
        }
        catch (Exception ex)
        {
            PluginLog.Write("启动喊话接口出错：" + ex);
        }
    }
}
