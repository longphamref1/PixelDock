using System.IO;
using PhotoImporter.Models;

namespace PhotoImporter.Services;

public static class PhotoStateService
{
    private static string GetKey(string destinationRoot, string fullPath) =>
        Path.GetRelativePath(destinationRoot, fullPath);

    /// <summary>Loads previously saved Liked / marked-for-delete state (if any) into a freshly created PhotoItem.</summary>
    public static void ApplyPersistedState(AppSettings settings, string destinationRoot, PhotoItem photo)
    {
        var key = GetKey(destinationRoot, photo.FullPath);
        if (settings.PhotoStates.TryGetValue(key, out var state))
        {
            photo.IsLiked = state.IsLiked;
            photo.IsMarkedForDelete = state.IsMarkedForDelete;
        }
    }

    /// <summary>Persists the current Liked / marked-for-delete state of a photo. Entries where both
    /// flags are false are removed instead of stored, so the settings file doesn't grow unbounded.</summary>
    public static void PersistState(AppSettings settings, string destinationRoot, PhotoItem photo)
    {
        var key = GetKey(destinationRoot, photo.FullPath);

        if (!photo.IsLiked && !photo.IsMarkedForDelete)
        {
            settings.PhotoStates.Remove(key);
        }
        else
        {
            settings.PhotoStates[key] = new PhotoState
            {
                IsLiked = photo.IsLiked,
                IsMarkedForDelete = photo.IsMarkedForDelete
            };
        }

        settings.Save();
    }

    /// <summary>Removes saved state for photos that no longer exist on disk (e.g. after a delete),
    /// keeping the settings file from accumulating orphaned entries over time.</summary>
    public static void PruneMissingFiles(AppSettings settings, string destinationRoot)
    {
        var staleKeys = settings.PhotoStates.Keys
            .Where(key => !File.Exists(Path.Combine(destinationRoot, key)))
            .ToList();

        if (staleKeys.Count == 0)
        {
            return;
        }

        foreach (var key in staleKeys)
        {
            settings.PhotoStates.Remove(key);
        }

        settings.Save();
    }
}
