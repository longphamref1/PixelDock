using System.IO;
using PixelDock.Models;

namespace PixelDock.Services;

public static class LibraryDiscoveryService
{
    /// <summary>A "library" is any folder under destinationRoot that directly contains at least
    /// one photo or video (matches how the import path template always produces leaf folders).
    /// Most recently imported libraries come first.</summary>
    public static List<PhotoLibrary> DiscoverLibraries(
        string destinationRoot,
        IReadOnlyDictionary<string, string> customNames,
        IReadOnlyDictionary<string, DateTime> importedAt,
        string? pathTemplate)
    {
        var results = new List<PhotoLibrary>();

        if (string.IsNullOrWhiteSpace(destinationRoot) || !Directory.Exists(destinationRoot))
        {
            return results;
        }

        // Folder names on disk may differ in letter case from the stored keys (Windows paths are
        // case-insensitive), so look the import times up case-insensitively, keeping the newest.
        var importedAtLookup = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, time) in importedAt)
        {
            if (!importedAtLookup.TryGetValue(path, out var existing) || time > existing)
            {
                importedAtLookup[path] = time;
            }
        }

        TryAddLibrary(results, destinationRoot, "", customNames, importedAtLookup, pathTemplate);

        var enumerationOptions = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var folder in Directory.EnumerateDirectories(destinationRoot, "*", enumerationOptions))
        {
            var relativePath = Path.GetRelativePath(destinationRoot, folder);
            TryAddLibrary(results, folder, relativePath, customNames, importedAtLookup, pathTemplate);
        }

        return results
            .OrderByDescending(l => l.LastImportedAt)
            .ThenByDescending(l => l.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void TryAddLibrary(
        List<PhotoLibrary> results, string folder, string relativePath,
        IReadOnlyDictionary<string, string> customNames,
        IReadOnlyDictionary<string, DateTime> importedAt,
        string? pathTemplate)
    {
        // The "Nén" subfolder holds compressed exports of photos already listed in their parent
        // library - it's a companion output, not a library of its own.
        if (string.Equals(Path.GetFileName(folder), JpgCompressionService.CompressedSubfolderName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var mediaCount = Directory.EnumerateFiles(folder).Count(MediaExtensions.IsMedia);
        if (mediaCount == 0)
        {
            return;
        }

        var autoName = LibraryNamingService.BuildAutoName(relativePath, pathTemplate);
        var (group, shortName) = LibraryNamingService.BuildTreeLabels(relativePath, pathTemplate);

        // Libraries imported before import times were recorded fall back to when their folder was
        // created, which is when the first import into it happened.
        var lastImportedAt = importedAt.TryGetValue(relativePath, out var recorded)
            ? recorded
            : Directory.GetCreationTime(folder);

        results.Add(new PhotoLibrary
        {
            RelativePath = relativePath,
            FullPath = folder,
            AutoName = autoName,
            LastImportedAt = lastImportedAt,
            MediaCount = mediaCount,
            GroupName = group,
            ShortName = shortName,
            DisplayName = customNames.TryGetValue(relativePath, out var custom) ? custom : autoName
        });
    }
}
