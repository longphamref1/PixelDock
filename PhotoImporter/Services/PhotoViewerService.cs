using System.IO;
using System.Windows.Media.Imaging;
using PhotoImporter.Models;

namespace PhotoImporter.Services;

public static class PhotoViewerService
{
    public static List<PhotoItem> EnumeratePhotos(string rootFolder)
    {
        var results = new List<PhotoItem>();

        foreach (var filePath in Directory.EnumerateFiles(rootFolder, "*.*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(filePath).ToLowerInvariant();
            if (!SupportedImageExtensions.All.Contains(extension))
            {
                continue;
            }

            var directoryName = Path.GetDirectoryName(filePath) ?? rootFolder;
            var relativeFolder = Path.GetRelativePath(rootFolder, directoryName);
            if (relativeFolder == ".")
            {
                relativeFolder = "";
            }

            results.Add(new PhotoItem
            {
                FullPath = filePath,
                FileName = Path.GetFileName(filePath),
                RelativeFolder = relativeFolder
            });
        }

        return results;
    }

    /// <summary>Tries to decode a small preview. Returns null (caller shows a placeholder) for
    /// formats the OS has no codec for - e.g. NEF/CR2 without the Windows "Raw Image Extension" installed.
    /// Reads the file into memory first (instead of BitmapImage.UriSource) so the resulting BitmapImage
    /// never keeps a lock on the original file - otherwise later operations like rotate-and-overwrite
    /// fail with "the process cannot access the file because it is being used by another process".</summary>
    public static BitmapImage? TryLoadThumbnail(string filePath, int decodePixelWidth = 180)
    {
        try
        {
            var fileBytes = File.ReadAllBytes(filePath);
            using var memoryStream = new MemoryStream(fileBytes);

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = decodePixelWidth;
            bitmap.StreamSource = memoryStream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
