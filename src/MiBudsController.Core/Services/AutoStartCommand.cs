namespace MiBudsController.Core.Services;

/// <summary>
/// 开机自启注册表命令的纯路径解析：用于区分当前版本的自启项与旧版本遗留的自启项。
/// </summary>
public static class AutoStartCommand
{
    /// <summary>本应用的可执行文件名。</summary>
    public const string ExecutableName = "MiBudsController.exe";

    /// <summary>
    /// 从 Run 注册表值中提取可执行文件路径，支持带引号路径与不带引号但带参数的路径。
    /// 解析失败时返回 null。
    /// </summary>
    public static string? GetExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        string text = command.Trim();
        string path;
        if (text.StartsWith('"'))
        {
            int closingQuote = text.IndexOf('"', 1);
            if (closingQuote <= 1)
            {
                return null;
            }

            path = text[1..closingQuote];
        }
        else
        {
            int exeIndex = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIndex < 0)
            {
                return null;
            }

            path = text[..(exeIndex + 4)];
        }

        try
        {
            path = Environment.ExpandEnvironmentVariables(path.Trim());
            return string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// 判断 Run 注册表值是否为旧版本 MiBudsController 的自启项：
    /// 必须指向 MiBudsController.exe，且路径与当前正在运行的程序不同。
    /// </summary>
    public static bool IsLegacyRegistration(string? registeredCommand, string currentExecutablePath)
    {
        string? registered = GetExecutablePath(registeredCommand);
        if (registered is null
            || !string.Equals(Path.GetFileName(registered), ExecutableName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string current;
        try
        {
            current = Path.GetFullPath(currentExecutablePath.Trim().Trim('"'));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return !string.Equals(
            registered.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }
}
