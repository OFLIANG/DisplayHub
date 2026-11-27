using System.IO;

namespace CodexBridge.Codex;

public static class CodexExecutableLocator
{
    private static readonly string[] CandidateFileNames = ["codex.exe", "codex.cmd"];

    public static string? Find(string? pathValue, IReadOnlyList<string> knownPaths)
    {
        var comparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var visitedCandidates = new HashSet<string>(comparer);

        if (pathValue is not null)
        {
            foreach (var entry in pathValue.Split(Path.PathSeparator))
            {
                var found = FindInDirectory(entry, visitedCandidates);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        foreach (var entry in knownPaths)
        {
            if (!TryGetFullPath(entry, out var fullPath))
            {
                continue;
            }

            if (File.Exists(fullPath) && visitedCandidates.Add(fullPath))
            {
                return fullPath;
            }

            var found = FindInDirectory(fullPath, visitedCandidates);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static string? FindInDirectory(string? directory, HashSet<string> visitedCandidates)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        foreach (var fileName in CandidateFileNames)
        {
            if (!TryGetFullPath(Path.Combine(directory.Trim(), fileName), out var candidate) ||
                !visitedCandidates.Add(candidate))
            {
                continue;
            }

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool TryGetFullPath(string? path, out string fullPath)
    {
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            fullPath = Path.GetFullPath(path.Trim());
            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
