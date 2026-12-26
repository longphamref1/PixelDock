using System.IO;
using System.Windows.Media.Imaging;
using PixelDock.Models;

namespace PixelDock.Services;

public static class PhotoViewerService
{
    /// <summary>Sizes up to this use the Windows thumbnail cache for RAW files; larger requests
    /// (the big preview) decode the RAW itself so the image is not an upscaled small thumbnail.</summary>
    private const int MaxShellThumbnailSize = 512;

    public static List<PhotoItem> EnumeratePhotos(string rootFolder)
    {
        var results = new List<PhotoItem>();

        foreach (var filePath in Directory.EnumerateFiles(rootFolder, "*.*", SearchOption.AllDirectories))
        {
            if (!MediaExtensions.IsMedia(filePath))
            {
                continue;
            }

            var directoryName = Path.GetDirectoryName(filePath) ?? rootFolder;
            var relativeFolder = Path.GetRelativePath(rootFolder, directoryName);
            if (relativeFolder == ".")
            {
                relativeFolder = "";
            }

            // Skip the "Nén" companion folder - those are compressed exports of photos already
            // listed here from their original location, not separate photos to browse/curate.
            var folderSegments = relativeFolder.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (folderSegments.Any(s => string.Equals(s, JpgCompressionService.CompressedSubfolderName, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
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

    /// <summary>Tries to produce a preview. Returns null (caller shows a placeholder) when none can be made.
    /// - Video: Windows thumbnail cache only (never read the video file itself).
    /// - RAW, small sizes: Windows thumbnail cache first (embedded preview, cached), which avoids
    ///   decoding the full sensor image for every grid cell; falls back to decoding below.
    /// - Everything else: decoded with WPF. The file is opened with OnLoad caching and closed right
    ///   away (instead of BitmapImage.UriSource), so the bitmap never keeps a lock on the original -
    ///   otherwise rotate-and-overwrite fails with "the process cannot access the file".</summary>
    public static BitmapSource? TryLoadThumbnail(string filePath, int decodePixelWidth = 180)
    {
        if (MediaExtensions.IsVideo(filePath))
        {
            return ShellThumbnailService.TryGetThumbnail(filePath, Math.Max(decodePixelWidth, 256));
        }

        if (MediaExtensions.IsRawImage(filePath) && decodePixelWidth <= MaxShellThumbnailSize)
        {
            var shellThumbnail = ShellThumbnailService.TryGetThumbnail(filePath, Math.Max(decodePixelWidth, 256));
            if (shellThumbnail != null)
            {
                return shellThumbnail;
            }
        }

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            // Honour the EXIF Orientation tag (portrait shots are stored as landscape pixels + tag).
            var angle = ImageOrientation.ReadClockwiseAngle(
                BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None));
            stream.Position = 0;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.Rotation = ImageOrientation.ToRotation(angle);
            bitmap.DecodePixelWidth = decodePixelWidth;
            bitmap.StreamSource = stream;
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
