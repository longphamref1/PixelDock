using System.IO;
using PhotoImporter.Models;

namespace PhotoImporter.Services;

public static class LibraryDiscoveryService
{
    /// <summary>A "library" is any folder under destinationRoot that directly contains at least
    /// one supported photo file (matches how the import path template always produces leaf folders).</summary>
    public static List<PhotoLibrary> DiscoverLibraries(
        string destinationRoot, IReadOnlyDictionary<string, string> customNames, string? pathTemplate)
    {
        var results = new List<PhotoLibrary>();

        if (string.IsNullOrWhiteSpace(destinationRoot) || !Directory.Exists(destinationRoot))
        {
            return results;
        }

        TryAddLibrary(results, destinationRoot, destinationRoot, "", customNames, pathTemplate);

        foreach (var folder in Directory.EnumerateDirectories(destinationRoot, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(destinationRoot, folder);
            TryAddLibrary(results, destinationRoot, folder, relativePath, customNames, pathTemplate);
        }

        return results.OrderByDescending(l => l.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void TryAddLibrary(
        List<PhotoLibrary> results, string destinationRoot, string folder, string relativePath,
        IReadOnlyDictionary<string, string> customNames, string? pathTemplate)
    {
        var hasPhotos = Directory.EnumerateFiles(folder)
            .Any(f => SupportedImageExtensions.All.Contains(Path.GetExtension(f).ToLowerInvariant()));

        if (!hasPhotos)
        {
            return;
        }

        var autoName = LibraryNamingService.BuildAutoName(relativePath, pathTemplate);

        results.Add(new PhotoLibrary
        {
            RelativePath = relativePath,
            FullPath = folder,
            AutoName = autoName,
            DisplayName = customNames.TryGetValue(relativePath, out var custom) ? custom : autoName
        });
    }
}
