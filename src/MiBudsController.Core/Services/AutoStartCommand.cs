namespace MiBudsController.Core.Services;

/// <summary>
/// 开机自启注册表命令的纯路径解析：用于区分当前版本的自启项与旧版本遗留的自启项。
/// </summary>
public static class AutoStartCommand
{
    /// <summary>本应用的可执行文件名。</summary>
    public const string ExecutableName = "MiBudsController.exe";

    /// <summary>通过开机自启项启动时附加的命令行参数。</summary>
    public const string StartupArgument = "--minimized";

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

    /// <summary>生成写入 Run 注册表的启动命令。</summary>
    public static string BuildRegistrationCommand(string executablePath) =>
        $"\"{executablePath}\" {StartupArgument}";

    /// <summary>判断本次进程是否由开机自启项以 --minimized 参数启动。</summary>
    public static bool IsStartupLaunch(IEnumerable<string> arguments) =>
        arguments.Any(argument => string.Equals(argument, StartupArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 判断 Run 注册表值是否为有效的 MiBudsController 自启项。
    /// </summary>
    public static bool IsMiBudsRegistration(string? registeredCommand)
    {
        string? registered = GetExecutablePath(registeredCommand);
        return registered is not null
            && string.Equals(Path.GetFileName(registered), ExecutableName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断遗留自启项的可执行文件目录是否与当前版本目录一致。
    /// 只比较目录，不要求旧项里的 exe 仍然存在；路径大小写不敏感。
    /// </summary>
    public static bool IsSameDirectory(string? registeredCommand, string currentExecutablePath)
    {
        string? registered = GetExecutablePath(registeredCommand);
        if (registered is null)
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

        string? registeredDirectory = Path.GetDirectoryName(registered.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string? currentDirectory = Path.GetDirectoryName(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (registeredDirectory is null || currentDirectory is null)
        {
            return false;
        }

        return string.Equals(
            registeredDirectory,
            currentDirectory,
            StringComparison.OrdinalIgnoreCase);
    }
}
