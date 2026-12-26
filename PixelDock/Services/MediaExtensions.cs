using System.IO;

namespace PixelDock.Services;

/// <summary>File types the app knows about. Images and videos are kept as separate lists because
/// they are handled differently: images get decoded/rotated/previewed in-app, videos are only
/// imported, shown in the grid (Windows shell thumbnail) and opened in the system player.</summary>
public static class MediaExtensions
{
    public static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".dng",
        ".nef", // Nikon RAW
        ".cr2", ".cr3" // Canon RAW
    };

    public static readonly HashSet<string> RawImages = new(StringComparer.OrdinalIgnoreCase)
    {
        ".nef", ".cr2", ".cr3", ".dng"
    };

    public static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mov", ".mp4", ".m4v", ".avi", ".mts", ".m2ts"
    };

    public static bool IsImage(string filePath) => Images.Contains(Path.GetExtension(filePath));

    public static bool IsRawImage(string filePath) => RawImages.Contains(Path.GetExtension(filePath));

    public static bool IsVideo(string filePath) => Videos.Contains(Path.GetExtension(filePath));

    /// <summary>Anything that is imported and shown in a library: photos and videos.</summary>
    public static bool IsMedia(string filePath) => IsImage(filePath) || IsVideo(filePath);
}
