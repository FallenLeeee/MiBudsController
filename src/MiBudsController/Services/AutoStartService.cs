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

    /// <summary>检查自启注册表项当前是否存在。</summary>
    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 启动时清理旧版本遗留的自启项：若 Run 下的 MiBudsController 指向另一个
    /// MiBudsController.exe（包括已不存在的旧目录），删除该值并返回被移除的旧路径；
    /// 当前版本自己注册的自启项会被保留。失败或无需清理时返回 null。
    /// </summary>
    public static string? RemoveLegacyAutoStartEntry()
    {
        try
        {
            string currentPath = GetExecutablePath();
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            string? registeredCommand = key?.GetValue(ValueName) as string;
            if (key is null
                || registeredCommand is null
                || !AutoStartCommand.IsLegacyRegistration(registeredCommand, currentPath))
            {
                return null;
            }

            string? legacyPath = AutoStartCommand.GetExecutablePath(registeredCommand);
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            return legacyPath;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 设置或移除自启项：启用时写入带引号的 exe 路径 + --minimized，
    /// 禁用时删除同名值；注册表被策略锁定等异常会被忽略。
    /// </summary>
    public static void SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
            {
                string exe = GetExecutablePath();
                key.SetValue(ValueName, $"\"{exe}\" --minimized");
            }
            else if (key.GetValue(ValueName) is not null)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // 注册表可能被策略锁定；界面开关保持本地状态即可。
        }
    }
}
