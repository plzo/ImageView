using ImageView.App;
using Microsoft.Win32;

internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static int _assertions;

    // Default execution does not read/write the registry and never opens Windows settings.
    // Only run --allow-registry-writes after explicit permission; every registry test uses
    // HKCU\Software\ImageView.Test-{GUID}, not the user's real association locations.
    private static int Main(string[] args)
    {
        if (args.Length > 1 || (args.Length == 1 && args[0] != "--allow-registry-writes"))
        {
            Console.Error.WriteLine("Usage: ImageView.Integration.Tests [--allow-registry-writes]");
            return 2;
        }
        Run("Supported extensions are exact and read-only", Extensions);
        Run("Old executable registrations are detected without registry access", StaleCommands);
        Run("Executable path validation without registry access", PathValidation);
        if (args.Length == 1)
        {
            Run("Isolated registration and idempotent cleanup", () => InIsolatedRegistry(Registration));
            Run("Unregister preserves foreign values and extension defaults", () => InIsolatedRegistry(PreserveForeignValues));
            Run("Unregister preserves overwritten application values", () => InIsolatedRegistry(PreserveOverwrittenValues));
            Run("Test injection rejects nested registry roots", () => InIsolatedRegistry(TestRootValidation));
        }
        else
        {
            Console.WriteLine("SKIP registry tests: explicit permission and --allow-registry-writes are required.");
        }
        Console.WriteLine("Windows default-app settings were not opened.");
        Console.WriteLine($"RESULT: {_passed} passed, {_failed} failed; {_assertions} assertions.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Extensions()
    {
        Check(WindowsIntegration.SupportedExtensions.SequenceEqual(new[]
        {
            ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp", ".gif", ".ico", ".wdp", ".jxr"
        }), "Unexpected supported extension set.");
        var mutableView = (IList<string>)WindowsIntegration.SupportedExtensions;
        Check(mutableView.IsReadOnly, "Extensions must be immutable.");
        Throws<NotSupportedException>(() => mutableView[0] = ".other");
    }

    private static void StaleCommands()
    {
        var exe = ExecutablePath();
        Check(!WindowsIntegration.IsDifferentExecutable($"\"{exe}\" \"%1\"", exe), "Current executable was marked stale.");
        Check(!WindowsIntegration.IsDifferentExecutable($"\"{exe.ToUpperInvariant()}\" \"%1\"", exe), "Path comparison should ignore case.");
        Check(WindowsIntegration.IsDifferentExecutable("\"D:\\old version\\ImageView.exe\" \"%1\"", exe), "Old executable was not detected.");
        Check(WindowsIntegration.IsDifferentExecutable("\"broken", exe), "Malformed command should be flagged.");
    }
    private static void PathValidation()
    {
        string executablePath = ExecutablePath();
        Check(WindowsIntegration.ValidateExecutablePath(executablePath) == Path.GetFullPath(executablePath), "Absolute executable rejected.");
        string upperExtension = Path.ChangeExtension(executablePath, ".EXE");
        Check(WindowsIntegration.ValidateExecutablePath(upperExtension) == Path.GetFullPath(upperExtension), "Upper-case .EXE rejected.");
        Throws<ArgumentNullException>(() => WindowsIntegration.ValidateExecutablePath(null!));
        Throws<ArgumentException>(() => WindowsIntegration.ValidateExecutablePath(""));
        Throws<ArgumentException>(() => WindowsIntegration.ValidateExecutablePath("   "));
        Throws<ArgumentException>(() => WindowsIntegration.ValidateExecutablePath("\"" + executablePath + "\""));
        Throws<ArgumentException>(() => WindowsIntegration.ValidateExecutablePath(executablePath + "\" --other"));
        Throws<ArgumentException>(() => WindowsIntegration.ValidateExecutablePath("ImageView.exe"));
        Throws<ArgumentException>(() => WindowsIntegration.ValidateExecutablePath(@"relative\ImageView.exe"));
        Throws<ArgumentException>(() => WindowsIntegration.ValidateExecutablePath(typeof(Program).Assembly.Location));
        string missing = Path.Combine(Path.GetDirectoryName(executablePath)!, Guid.NewGuid() + ".exe");
        Throws<FileNotFoundException>(() => WindowsIntegration.ValidateExecutablePath(missing));
        Throws<ArgumentNullException>(() => WindowsIntegration.RegisterCurrentUser(null!, executablePath));
        Throws<ArgumentNullException>(() => WindowsIntegration.UnregisterCurrentUser(null!));
    }

    private static void Registration(RegistryKey root, string executablePath)
    {
        WindowsIntegration.UnregisterCurrentUser(root); // No prior registration is also valid.
        WindowsIntegration.RegisterCurrentUser(root, executablePath);
        WindowsIntegration.RegisterCurrentUser(root, executablePath);
        string command = $"\"{executablePath}\" \"%1\"";
        string icon = $"\"{executablePath}\",0";
        ExpectString(root, @"Software\Classes\ImageView.Image", "", "ImageView 图像");
        ExpectString(root, @"Software\Classes\ImageView.Image\DefaultIcon", "", icon);
        ExpectString(root, @"Software\Classes\ImageView.Image\shell\open\command", "", command);
        ExpectString(root, @"Software\Classes\Applications\ImageView.exe", "FriendlyAppName", "ImageView");
        ExpectString(root, @"Software\Classes\Applications\ImageView.exe\DefaultIcon", "", icon);
        ExpectString(root, @"Software\Classes\Applications\ImageView.exe\shell\open\command", "", command);
        ExpectString(root, @"Software\ImageView", "RegistrationExecutablePath", executablePath);
        ExpectString(root, @"Software\ImageView\Capabilities", "ApplicationName", "ImageView");
        ExpectString(root, @"Software\ImageView\Capabilities", "ApplicationIcon", icon);
        ExpectString(root, @"Software\ImageView\Capabilities", "ApplicationDescription", "使用 ImageView 查看与分析图像。");
        ExpectString(root, @"Software\RegisteredApplications", "ImageView", @"Software\ImageView\Capabilities");
        foreach (string extension in WindowsIntegration.SupportedExtensions)
        {
            ExpectString(root, @"Software\Classes\" + extension + @"\OpenWithProgids", "ImageView.Image", "");
            ExpectMissingValue(root, @"Software\Classes\" + extension, "");
            ExpectString(root, @"Software\Classes\Applications\ImageView.exe\SupportedTypes", extension, "");
            ExpectString(root, @"Software\ImageView\Capabilities\FileAssociations", extension, "ImageView.Image");
        }
        ExpectMissingKey(root, @"Software\Microsoft"); // No UserChoice or Explorer defaults created.

        WindowsIntegration.UnregisterCurrentUser(root);
        WindowsIntegration.UnregisterCurrentUser(root);
        ExpectMissingKey(root, @"Software\Classes\ImageView.Image");
        ExpectMissingKey(root, @"Software\Classes\Applications\ImageView.exe");
        ExpectMissingKey(root, @"Software\ImageView");
        ExpectMissingValue(root, @"Software\RegisteredApplications", "ImageView");
        foreach (string extension in WindowsIntegration.SupportedExtensions)
        {
            using var key = root.OpenSubKey(@"Software\Classes\" + extension);
            Check(key is not null, "Unregister must not delete extension keys.");
            ExpectMissingValue(root, @"Software\Classes\" + extension + @"\OpenWithProgids", "ImageView.Image");
        }
    }

    private static void PreserveForeignValues(RegistryKey root, string executablePath)
    {
        const string userChoice = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.jpg\UserChoice";
        Set(root, @"Software\Classes\.jpg", "", "Other.Image");
        Set(root, @"Software\Classes\.jpg\OpenWithProgids", "Other.Image", "");
        Set(root, @"Software\RegisteredApplications", "OtherApp", @"Software\Other\Capabilities");
        Set(root, userChoice, "ProgId", "Other.Image");
        Set(root, userChoice, "Hash", "test-only-not-a-real-userchoice");
        Set(root, @"Software\Classes\ImageView.Image", "ForeignValue", "keep");
        Set(root, @"Software\Classes\ImageView.Image\shell\custom", "", "keep");
        Set(root, @"Software\Classes\Applications\ImageView.exe\SupportedTypes", ".other", "keep");
        Set(root, @"Software\ImageView\Capabilities\FileAssociations", ".other", "Other.Image");
        Set(root, @"Software\ImageView", "ForeignValue", "keep");

        WindowsIntegration.RegisterCurrentUser(root, executablePath);
        ExpectString(root, @"Software\Classes\.jpg", "", "Other.Image");
        ExpectString(root, userChoice, "ProgId", "Other.Image");
        ExpectString(root, userChoice, "Hash", "test-only-not-a-real-userchoice");
        WindowsIntegration.UnregisterCurrentUser(root);
        WindowsIntegration.UnregisterCurrentUser(root);

        ExpectString(root, @"Software\Classes\.jpg", "", "Other.Image");
        ExpectString(root, @"Software\Classes\.jpg\OpenWithProgids", "Other.Image", "");
        ExpectString(root, @"Software\RegisteredApplications", "OtherApp", @"Software\Other\Capabilities");
        ExpectString(root, userChoice, "ProgId", "Other.Image");
        ExpectString(root, userChoice, "Hash", "test-only-not-a-real-userchoice");
        ExpectString(root, @"Software\Classes\ImageView.Image", "ForeignValue", "keep");
        ExpectString(root, @"Software\Classes\ImageView.Image\shell\custom", "", "keep");
        ExpectString(root, @"Software\Classes\Applications\ImageView.exe\SupportedTypes", ".other", "keep");
        ExpectString(root, @"Software\ImageView\Capabilities\FileAssociations", ".other", "Other.Image");
        ExpectString(root, @"Software\ImageView", "ForeignValue", "keep");
    }

    private static void PreserveOverwrittenValues(RegistryKey root, string executablePath)
    {
        WindowsIntegration.RegisterCurrentUser(root, executablePath);
        Set(root, @"Software\Classes\ImageView.Image\shell\open\command", "", "other command");
        Set(root, @"Software\Classes\ImageView.Image\DefaultIcon", "", "other icon");
        Set(root, @"Software\Classes\Applications\ImageView.exe", "FriendlyAppName", "Other");
        Set(root, @"Software\ImageView\Capabilities\FileAssociations", ".jpg", "Other.Image");
        Set(root, @"Software\RegisteredApplications", "ImageView", @"Software\Other\Capabilities");
        Set(root, @"Software\Classes\.jpg\OpenWithProgids", "ImageView.Image", 123, RegistryValueKind.DWord);
        WindowsIntegration.UnregisterCurrentUser(root);
        ExpectString(root, @"Software\Classes\ImageView.Image\shell\open\command", "", "other command");
        ExpectString(root, @"Software\Classes\ImageView.Image\DefaultIcon", "", "other icon");
        ExpectString(root, @"Software\Classes\Applications\ImageView.exe", "FriendlyAppName", "Other");
        ExpectString(root, @"Software\ImageView\Capabilities\FileAssociations", ".jpg", "Other.Image");
        ExpectString(root, @"Software\RegisteredApplications", "ImageView", @"Software\Other\Capabilities");
        using var key = root.OpenSubKey(@"Software\Classes\.jpg\OpenWithProgids");
        Check(key?.GetValue("ImageView.Image") is int value && value == 123, "Unregister deleted a changed value type.");
        Check(key!.GetValueKind("ImageView.Image") == RegistryValueKind.DWord, "Foreign value type changed.");
    }

    private static void TestRootValidation(RegistryKey root, string executablePath)
    {
        using var nested = root.CreateSubKey("Nested", writable: true)!;
        Throws<ArgumentException>(() => WindowsIntegration.RegisterCurrentUser(nested, executablePath));
        Throws<ArgumentException>(() => WindowsIntegration.UnregisterCurrentUser(nested));
        Check(nested.SubKeyCount == 0 && nested.ValueCount == 0, "Rejected test root was modified.");
    }

    private static string ExecutablePath()
    {
        string path = Environment.ProcessPath ?? throw new InvalidOperationException("Environment.ProcessPath is unavailable.");
        if (!Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Run these tests with the Windows .exe apphost.");
        return Path.GetFullPath(path);
    }

    private static void InIsolatedRegistry(Action<RegistryKey, string> test)
    {
        string path = @"Software\ImageView.Test-" + Guid.NewGuid().ToString("D");
        string executablePath = ExecutablePath();
        var root = Registry.CurrentUser.CreateSubKey(path, writable: true)
            ?? throw new InvalidOperationException("Cannot create isolated test root.");
        Console.WriteLine(@"Isolated registry root: HKCU\" + path);
        try
        {
            using (root) test(root, executablePath);
        }
        finally
        {
            // The only recursive delete is the unique root owned by this test.
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    private static void Set(RegistryKey root, string path, string name, object value, RegistryValueKind kind = RegistryValueKind.String)
    {
        using var key = root.CreateSubKey(path, writable: true)!;
        key.SetValue(name, value, kind);
    }

    private static void ExpectString(RegistryKey root, string path, string name, string expected)
    {
        using var key = root.OpenSubKey(path);
        Check(key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string actual && actual == expected,
            $"Unexpected registry value: {path} [{name}].");
        Check(key!.GetValueKind(name) == RegistryValueKind.String, $"Unexpected registry type: {path} [{name}].");
    }

    private static void ExpectMissingValue(RegistryKey root, string path, string name)
    {
        using var key = root.OpenSubKey(path);
        Check(key?.GetValue(name) is null, $"Registry value should be absent: {path} [{name}].");
    }

    private static void ExpectMissingKey(RegistryKey root, string path)
    {
        using var key = root.OpenSubKey(path);
        Check(key is null, $"Registry key should be absent: {path}.");
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"FAIL {name}: {ex}");
        }
    }

    private static void Check(bool condition, string message)
    {
        _assertions++;
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        _assertions++;
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
