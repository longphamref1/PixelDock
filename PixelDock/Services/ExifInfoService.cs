using System.IO;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using PixelDock.Models;

namespace PixelDock.Services;

/// <summary>The handful of shooting values shown in the info panel / big viewer. Any may be null.</summary>
public sealed record ShotInfo(
    string? Shutter, string? Aperture, string? Iso, string? FocalLength,
    string? Camera, string? TakenAt, int? Width, int? Height, long? FileSize);

public static class ExifInfoService
{
    public static ShotInfo ReadShotInfo(string filePath)
    {
        long? size = null;
        try
        {
            size = new FileInfo(filePath).Length;
        }
        catch
        {
            // ignore
        }

        if (MediaExtensions.IsVideo(filePath))
        {
            return new ShotInfo(null, null, null, null, null, null, null, null, size);
        }

        try
        {
            var directories = ImageMetadataReader.ReadMetadata(filePath);
            var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();

            var camera = CameraNameResolver.Resolve(directories);
            if (camera == CameraNameResolver.UnknownCamera)
            {
                camera = null!;
            }

            string? takenAt = null;
            var date = CameraNameResolver.GetDateTaken(directories);
            if (date != null)
            {
                takenAt = date.Value.ToString("dd/MM/yyyy HH:mm");
            }

            int? width = null, height = null;
            if (subIfd != null && subIfd.TryGetInt32(ExifDirectoryBase.TagExifImageWidth, out var w) &&
                subIfd.TryGetInt32(ExifDirectoryBase.TagExifImageHeight, out var h) && w > 0 && h > 0)
            {
                width = w;
                height = h;
            }

            var aperture = subIfd?.GetDescription(ExifDirectoryBase.TagFNumber);
            if (aperture != null && aperture.StartsWith("f/", StringComparison.OrdinalIgnoreCase))
            {
                aperture = "ƒ/" + aperture[2..];
            }

            var exposure = subIfd?.GetDescription(ExifDirectoryBase.TagExposureTime);
            if (exposure != null && exposure.EndsWith(" sec", StringComparison.OrdinalIgnoreCase))
            {
                exposure = exposure[..^4];
            }

            var focal = subIfd?.GetDescription(ExifDirectoryBase.TagFocalLength)?.Replace(" ", "");

            return new ShotInfo(exposure, aperture, subIfd?.GetDescription(ExifDirectoryBase.TagIsoEquivalent),
                focal, camera, takenAt, width, height, size);
        }
        catch
        {
            return new ShotInfo(null, null, null, null, null, null, null, null, size);
        }
    }

    public static List<ExifField> BuildSummary(string filePath)
    {
        var result = new List<ExifField>
        {
            new() { Label = "Tên file", Value = Path.GetFileName(filePath) }
        };

        try
        {
            var fileInfo = new FileInfo(filePath);
            result.Add(new ExifField { Label = "Dung lượng", Value = FormatFileSize(fileInfo.Length) });
        }
        catch
        {
            // Ignore - file size is a nice-to-have, not essential.
        }

        try
        {
            var directories = ImageMetadataReader.ReadMetadata(filePath);
            var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();

            var make = ifd0?.GetDescription(ExifDirectoryBase.TagMake);
            var model = ifd0?.GetDescription(ExifDirectoryBase.TagModel);
            var camera = $"{make} {model}".Trim();
            if (!string.IsNullOrWhiteSpace(camera))
            {
                result.Add(new ExifField { Label = "Máy ảnh", Value = camera });
            }

            AddIfPresent(result, "Ngày chụp", subIfd?.GetDescription(ExifDirectoryBase.TagDateTimeOriginal));
            AddIfPresent(result, "Tốc độ màn trập", subIfd?.GetDescription(ExifDirectoryBase.TagExposureTime));
            AddIfPresent(result, "Khẩu độ", subIfd?.GetDescription(ExifDirectoryBase.TagFNumber));
            AddIfPresent(result, "ISO", subIfd?.GetDescription(ExifDirectoryBase.TagIsoEquivalent));
            AddIfPresent(result, "Tiêu cự", subIfd?.GetDescription(ExifDirectoryBase.TagFocalLength));
        }
        catch
        {
            // No readable EXIF (e.g. plain PNG, or an unsupported RAW) - show whatever was collected above.
        }

        return result;
    }

    private static void AddIfPresent(List<ExifField> result, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            result.Add(new ExifField { Label = label, Value = value });
        }
    }

    public static string FormatFileSize(long bytes)
    {
        double size = bytes;
        string[] units = { "B", "KB", "MB", "GB" };
        var unitIndex = 0;
        while (size >= 1024 && unitIndex < units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return $"{size:0.##} {units[unitIndex]}";
    }
}
