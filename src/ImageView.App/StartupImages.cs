using System.IO;

namespace ImageView.App;

internal static class StartupImages
{
    // Materialize before crossing the async startup boundary; do not depend on shell cwd.
    public static string[] Resolve(IEnumerable<string> arguments) => arguments
        .Where(argument => !argument.StartsWith("--", StringComparison.Ordinal))
        .Select(argument => Path.GetFullPath(argument))
        .Where(File.Exists)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
}
