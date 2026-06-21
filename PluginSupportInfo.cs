using PaintDotNet;
using System;

[assembly: PluginSupportInfo(typeof(NormalZRebuildPlugin.NormalZRebuildPluginSupportInfo))]

namespace NormalZRebuildPlugin;

public sealed class NormalZRebuildPluginSupportInfo
    : IPluginSupportInfo
{
    public string? DisplayName => "法线 Z 重建";

    public string? Author => "由 CodeLab 脚本本地转换";

    public string? Copyright => "适用于 Paint.NET 5.1.12";

    public Version Version => typeof(NormalZRebuildPluginSupportInfo).Assembly.GetName().Version ?? new Version(1, 0);

    public Uri? WebsiteUri => null;
}
