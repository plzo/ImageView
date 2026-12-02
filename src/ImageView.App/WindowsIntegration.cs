using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ImageView.App;

/// <summary>
/// 当前用户的文件关联候选项注册。不会修改 UserChoice 或扩展名默认值，也不会请求提权。
/// 调用方必须先说明影响并取得用户确认；注册后仍由用户在 Windows 设置中选择默认应用。
/// </summary>
public static class WindowsIntegration
{
    private const string ProgId = "ImageView.Image";
    private const string ApplicationName = "ImageView";
    private const string ImageDescription = "ImageView 图像";
    private const string ApplicationDescription = "使用 ImageView 查看与分析图像。";
    private const string ClassesPath = @"Software\Classes";
    private const string ApplicationPath = ClassesPath + @"\Applications\ImageView.exe";
    private const string ProductPath = @"Software\ImageView";
    private const string CapabilitiesPath = ProductPath + @"\Capabilities";
    private const string RegisteredApplicationsPath = @"Software\RegisteredApplications";
    private const string ExecutablePathValue = "RegistrationExecutablePath";

    /// <summary>可注册的扩展名（包含前导点）；集合不可修改。</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } = Array.AsReadOnly(new[]
    {
        ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp", ".gif", ".ico", ".wdp", ".jxr"
    });

    /// <summary>Read-only diagnosis of an ImageView registration left at an older EXE path.</summary>
    public static string? FindStaleOpenCommand(string executablePath)
    {
        foreach (var progId in new[] { ProgId, @"Applications\ImageView.exe" })
        {
            using var key = Registry.ClassesRoot.OpenSubKey(progId + @"\shell\open\command");
            if (key?.GetValue("") is string command && IsDifferentExecutable(command, executablePath)) return command;
        }
        return null;
    }

    internal static bool IsDifferentExecutable(string command, string executablePath)
    {
        var text = command.Trim();
        if (!text.StartsWith('"')) return !text.StartsWith(executablePath + " ", StringComparison.OrdinalIgnoreCase);
        int end = text.IndexOf('"', 1);
        return end <= 1 || !string.Equals(text[1..end], Path.GetFullPath(executablePath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 将调用方传入的 Environment.ProcessPath 注册为候选看图程序，不设为默认程序。
    /// 路径必须是存在的、未加引号的绝对 .exe 路径；注册表错误交由调用方显示。
    /// </summary>
    public static void RegisterCurrentUser(string executablePath)
    {
        string path = ValidateExecutablePath(executablePath);
        RegisterCore(Registry.CurrentUser, path);
        NotifyAssociationsChanged();
    }

    /// <summary>
    /// 仅移除本应用注册的值和清空后的本应用专用键。
    /// 保留扩展名键、UserChoice、他人值及他人子键，不切换默认程序。
    /// </summary>
    public static void UnregisterCurrentUser()
    {
        UnregisterCore(Registry.CurrentUser);
        NotifyAssociationsChanged();
    }

    /// <summary>只打开 Windows 默认应用设置；不自动选择或确认任何默认应用。</summary>
    public static void OpenDefaultAppsSettings()
    {
        using var process = Process.Start(new ProcessStartInfo("ms-settings:defaultapps")
        {
            UseShellExecute = true
        });
    }

    internal static string ValidateExecutablePath(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        if (executablePath.Contains('"'))
            throw new ArgumentException("程序路径不能包含引号。", nameof(executablePath));
        if (!Path.IsPathFullyQualified(executablePath))
            throw new ArgumentException("程序路径必须是绝对路径。", nameof(executablePath));

        string path = Path.GetFullPath(executablePath);
        if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("只能注册 .exe 可执行文件。", nameof(executablePath));
        if (!File.Exists(path))
            throw new FileNotFoundException("找不到要注册的可执行文件。", path);
        return path;
    }

    // 隔离测试使用同一实现，但严格拒绝真实 HKCU 根、真实 Software 键以及测试根的子键。
    // 测试调用方拥有并释放 root；这里不发送全局 Shell 通知，也不会打开设置。
    internal static void RegisterCurrentUser(RegistryKey root, string executablePath)
    {
        ValidateTestRoot(root);
        RegisterCore(root, ValidateExecutablePath(executablePath));
    }

    internal static void UnregisterCurrentUser(RegistryKey root)
    {
        ValidateTestRoot(root);
        UnregisterCore(root);
    }

    private static void ValidateTestRoot(RegistryKey root)
    {
        ArgumentNullException.ThrowIfNull(root);
        const string prefix = @"HKEY_CURRENT_USER\Software\ImageView.Test-";
        string name = root.Name;
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !Guid.TryParseExact(name[prefix.Length..], "D", out _))
            throw new ArgumentException(@"测试根必须是 HKCU\Software\ImageView.Test-{GUID}。", nameof(root));
    }

    private static void RegisterCore(RegistryKey root, string executablePath)
    {
        string icon = IconValue(executablePath);
        string command = OpenCommand(executablePath);
        string progIdPath = ClassesPath + @"\" + ProgId;

        // 保存路径以便便携 EXE 已移动/删除后仍可注销；注销不要求旧文件仍然存在。
        SetString(root, ProductPath, ExecutablePathValue, executablePath);
        SetString(root, progIdPath, "", ImageDescription);
        SetString(root, progIdPath + @"\DefaultIcon", "", icon);
        SetString(root, progIdPath + @"\shell\open\command", "", command);

        SetString(root, ApplicationPath, "FriendlyAppName", ApplicationName);
        SetString(root, ApplicationPath + @"\DefaultIcon", "", icon);
        SetString(root, ApplicationPath + @"\shell\open\command", "", command);

        SetString(root, CapabilitiesPath, "ApplicationName", ApplicationName);
        SetString(root, CapabilitiesPath, "ApplicationDescription", ApplicationDescription);
        SetString(root, CapabilitiesPath, "ApplicationIcon", icon);
        foreach (string extension in SupportedExtensions)
        {
            // 仅加入候选项，绝不设置 Software\Classes\.ext 的默认值。
            SetString(root, ClassesPath + @"\" + extension + @"\OpenWithProgids", ProgId, "");
            SetString(root, ApplicationPath + @"\SupportedTypes", extension, "");
            SetString(root, CapabilitiesPath + @"\FileAssociations", extension, ProgId);
        }
        SetString(root, RegisteredApplicationsPath, ApplicationName, CapabilitiesPath);
    }

    private static void UnregisterCore(RegistryKey root)
    {
        string? executablePath = ReadString(root, ProductPath, ExecutablePathValue);
        string progIdPath = ClassesPath + @"\" + ProgId;

        DeleteMatchingString(root, RegisteredApplicationsPath, ApplicationName, CapabilitiesPath);
        foreach (string extension in SupportedExtensions)
        {
            // 扩展名及 OpenWithProgids 是共享容器，即使变空也不删除。
            DeleteMatchingString(root, ClassesPath + @"\" + extension + @"\OpenWithProgids", ProgId, "");
            DeleteMatchingString(root, ApplicationPath + @"\SupportedTypes", extension, "");
            DeleteMatchingString(root, CapabilitiesPath + @"\FileAssociations", extension, ProgId);
        }

        if (executablePath is not null)
        {
            // 只删除与本次注册记录完全一致的值，保留被其他软件改写的内容。
            string command = OpenCommand(executablePath);
            string icon = IconValue(executablePath);
            DeleteMatchingString(root, progIdPath + @"\shell\open\command", "", command);
            DeleteMatchingString(root, progIdPath + @"\DefaultIcon", "", icon);
            DeleteMatchingString(root, ApplicationPath + @"\shell\open\command", "", command);
            DeleteMatchingString(root, ApplicationPath + @"\DefaultIcon", "", icon);
            DeleteMatchingString(root, CapabilitiesPath, "ApplicationIcon", icon);
            DeleteMatchingString(root, ProductPath, ExecutablePathValue, executablePath);
        }

        DeleteMatchingString(root, progIdPath, "", ImageDescription);
        DeleteMatchingString(root, ApplicationPath, "FriendlyAppName", ApplicationName);
        DeleteMatchingString(root, CapabilitiesPath, "ApplicationName", ApplicationName);
        DeleteMatchingString(root, CapabilitiesPath, "ApplicationDescription", ApplicationDescription);

        PruneApplicationKeys(root, progIdPath);
        PruneApplicationKeys(root, ApplicationPath);
        DeleteEmptyKey(root, ApplicationPath + @"\SupportedTypes");
        DeleteEmptyKey(root, ApplicationPath);
        DeleteEmptyKey(root, CapabilitiesPath + @"\FileAssociations");
        DeleteEmptyKey(root, CapabilitiesPath);
        DeleteEmptyKey(root, ProductPath);
    }

    private static string OpenCommand(string executablePath) => $"\"{executablePath}\" \"%1\"";
    private static string IconValue(string executablePath) => $"\"{executablePath}\",0";

    private static void SetString(RegistryKey root, string path, string name, string value)
    {
        using var key = root.CreateSubKey(path, writable: true)
            ?? throw new IOException($"无法创建注册表项：{path}");
        key.SetValue(name, value, RegistryValueKind.String);
    }

    private static string? ReadString(RegistryKey root, string path, string name)
    {
        using var key = root.OpenSubKey(path);
        if (key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string value)
            return null;
        return key.GetValueKind(name) == RegistryValueKind.String ? value : null;
    }

    private static void DeleteMatchingString(RegistryKey root, string path, string name, string expected)
    {
        using var key = root.OpenSubKey(path, writable: true);
        if (key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string actual
            && key.GetValueKind(name) == RegistryValueKind.String
            && string.Equals(actual, expected, StringComparison.Ordinal))
            key.DeleteValue(name, throwOnMissingValue: false);
    }

    private static void PruneApplicationKeys(RegistryKey root, string path)
    {
        DeleteEmptyKey(root, path + @"\shell\open\command");
        DeleteEmptyKey(root, path + @"\shell\open");
        DeleteEmptyKey(root, path + @"\shell");
        DeleteEmptyKey(root, path + @"\DefaultIcon");
        DeleteEmptyKey(root, path);
    }

    private static void DeleteEmptyKey(RegistryKey root, string path)
    {
        using (var key = root.OpenSubKey(path))
        {
            if (key is null || key.ValueCount != 0 || key.SubKeyCount != 0) return;
        }
        // 不递归删除；即使出现新的子键，DeleteSubKey 也不会将其连带删除。
        root.DeleteSubKey(path, throwOnMissingSubKey: false);
    }

    private static void NotifyAssociationsChanged()
        => SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0 /* SHCNF_IDLIST */, IntPtr.Zero, IntPtr.Zero);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}
