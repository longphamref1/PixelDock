using System.IO;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using PhotoImporter.Models;

namespace PhotoImporter.Services;

public static class ExifInfoService
{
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

    private static string FormatFileSize(long bytes)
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
