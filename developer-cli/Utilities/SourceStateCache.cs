using System.Security.Cryptography;
using System.Text;
using DeveloperCli.Installation;

namespace DeveloperCli.Utilities;

public static class SourceStateCache
{
    private static readonly string CacheDirectory = Path.Combine(Configuration.WorkspaceFolder, "developer-cli", "cache");

    public static bool IsUpToDate(string cacheKey)
    {
        var cachePath = GetCachePath(cacheKey);
        if (!File.Exists(cachePath)) return false;

        try
        {
            var savedState = File.ReadAllText(cachePath).Trim();
            return savedState == ComputeStateKey();
        }
        catch
        {
            return false;
        }
    }

    public static void Save(string cacheKey)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            File.WriteAllText(GetCachePath(cacheKey), ComputeStateKey());
        }
        catch
        {
            // Caching is best-effort; failures should not break the workflow
        }
    }

    private static string GetCachePath(string cacheKey)
    {
        return Path.Combine(CacheDirectory, $"{cacheKey}.hash");
    }

    /// <summary>
    ///     'git stash create' leaves out files that are not tracked yet, so a new file is told apart by its size and
    ///     the time it was last written.
    /// </summary>
    private static string UntrackedFilesState()
    {
        var untrackedFiles = ProcessHelper.StartProcess("git ls-files --others --exclude-standard", Configuration.SourceCodeFolder, redirectOutput: true, exitOnError: false)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return string.Join("|", untrackedFiles.Select(file => new FileInfo(Path.Combine(Configuration.SourceCodeFolder, file)))
            .Where(file => file.Exists)
            .Select(file => $"{file.FullName}:{file.Length}:{file.LastWriteTimeUtc.Ticks}")
        );
    }

    private static string ComputeStateKey()
    {
        var head = ProcessHelper.StartProcess("git rev-parse HEAD", Configuration.SourceCodeFolder, redirectOutput: true, exitOnError: false).Trim();
        var stash = ProcessHelper.StartProcess("git stash create", Configuration.SourceCodeFolder, redirectOutput: true, exitOnError: false).Trim();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{head}:{stash}:{UntrackedFilesState()}")));
    }
}
