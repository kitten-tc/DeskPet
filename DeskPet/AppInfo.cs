using System.Reflection;

namespace DeskPet;

/// <summary>
/// 版本号的唯一来源是 DeskPet.csproj 里的 &lt;Version&gt;。
/// 编译时 SDK 会把它写成程序集的 AssemblyInformationalVersion，这里运行时读回来，
/// 所以升级版本只改 csproj 一处，右键菜单底部、--version、关于 三处会一起变，不会各写各的。
/// </summary>
internal static class AppInfo
{
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        Assembly assembly = typeof(AppInfo).Assembly;
        string? info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(info))
        {
            // 带 SourceLink 的构建会写成 "2.5.1+3f2a9c1"，把 + 后面的提交号截掉
            int plus = info.IndexOf('+');
            return plus >= 0 ? info[..plus] : info;
        }

        // 极端情况（信息特性被裁掉）退回程序集版本号，留三位
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
