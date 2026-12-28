using System.Diagnostics;
using Microsoft.Win32;
using MiBudsController.Core.Services;

namespace MiBudsController.Services;

/// <summary>
/// 开机自启服务：为无打包 WinExe 写入当前用户注册表 HKCU\...\Run，
/// 启动参数带 --minimized，使应用开机后最小化到托盘。
/// </summary>
public static class AutoStartService
{
    /// <summary>当前用户“启动”注册表键路径。</summary>
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>本应用在注册表中的启动项名称。</summary>
    private const string ValueName = "MiBudsController";

    /// <summary>Windows“启动应用”开关（任务管理器 / 设置中的启用禁用状态）。</summary>
    private const string StartupApprovedRunKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private const byte StartupEnabledMarker = 0x02;
    private const byte StartupDisabledMarker = 0x03;

    /// <summary>取得当前可执行文件路径，多个来源都失败时回退到基目录下的 exe。</summary>
    public static string GetExecutablePath()
    {
        try
        {
            using Process process = Process.GetCurrentProcess();
            string? path = process.MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                return path;
            }
        }
        catch
        {
            // 主模块不可用时，继续尝试进程路径 / 基目录。
        }

        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath) && File.Exists(Environment.ProcessPath))
        {
            return Environment.ProcessPath;
        }

        return Path.Combine(AppContext.BaseDirectory, "MiBudsController.exe");
    }

    /// <summary>
    /// 启动项是否已注册且处于启用状态：Run 项存在，且 StartupApproved 没有将其禁用。
    /// StartupApproved 值不存在表示 Windows 默认启用。
    /// </summary>
    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(ValueName) is not string command || string.IsNullOrWhiteSpace(command))
            {
                return false;
            }

            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKeyPath, writable: false);
            if (approved?.GetValue(ValueName) is not byte[] state || state.Length == 0)
            {
                return true;
            }

            return state[0] == StartupEnabledMarker;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 启动时检查遗留自启项：仅当 Run 下存在 MiBudsController 项、且其可执行文件
    /// 所在目录与当前运行版本不同时，把路径原地更新为当前版本目录。
    /// 目录一致则保持原值；不新增或删除 Run 项，也不改动启用/禁用状态。
    /// 返回是否执行了路径迁移。
    /// </summary>
    public static bool MigrateLegacyAutoStartPath()
    {
        try
        {
            string currentPath = GetExecutablePath();
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            string? registeredCommand = key?.GetValue(ValueName) as string;
            if (key is null
                || registeredCommand is null
                || !AutoStartCommand.IsMiBudsRegistration(registeredCommand)
                || AutoStartCommand.IsSameDirectory(registeredCommand, currentPath))
            {
                return false;
            }

            key.SetValue(ValueName, AutoStartCommand.BuildRegistrationCommand(currentPath), RegistryValueKind.String);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 设置启停开关：启用时确保 Run 项指向当前 exe 并写入启用标记；
    /// 禁用时保留 Run 项注册，只把 StartupApproved 状态改为禁用。
    /// Run 项不存在时不会仅凭禁用操作新建它。注册表异常会被忽略。
    /// </summary>
    public static void SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
            {
                string exe = GetExecutablePath();
                key.SetValue(ValueName, AutoStartCommand.BuildRegistrationCommand(exe), RegistryValueKind.String);
                WriteStartupApprovedState(enabled: true);
            }
            else if (key.GetValue(ValueName) is not null)
            {
                WriteStartupApprovedState(enabled: false);
            }
        }
        catch
        {
            // 注册表可能被策略锁定；界面开关保持本地状态即可。
        }
    }

    /// <summary>
    /// 写入 Windows 启动开关：12 字节，首字节 0x02 启用 / 0x03 禁用；
    /// 禁用时后 8 字节写入禁用时间 FILETIME。
    /// </summary>
    private static void WriteStartupApprovedState(bool enabled)
    {
        using RegistryKey approved = Registry.CurrentUser.CreateSubKey(StartupApprovedRunKeyPath);
        var state = new byte[12];
        if (enabled)
        {
            state[0] = StartupEnabledMarker;
        }
        else
        {
            state[0] = StartupDisabledMarker;
            byte[] timestamp = BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc());
            Array.Copy(timestamp, 0, state, 4, timestamp.Length);
        }

        approved.SetValue(ValueName, state, RegistryValueKind.Binary);
    }
}
