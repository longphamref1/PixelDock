using System.IO;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace PhotoImporter.Services;

public static class CameraNameResolver
{
    public const string UnknownCamera = "Unknown Camera";

    public static string Resolve(IReadOnlyList<MetadataExtractor.Directory> directories)
    {
        var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();

        var make = ifd0?.GetDescription(ExifDirectoryBase.TagMake)?.Trim() ?? "";
        var model = ifd0?.GetDescription(ExifDirectoryBase.TagModel)?.Trim() ?? "";

        if (model.Contains("D810", StringComparison.OrdinalIgnoreCase))
        {
            return "Nikon D810";
        }

        if (model.Contains("6D", StringComparison.OrdinalIgnoreCase) &&
            (make.Contains("Canon", StringComparison.OrdinalIgnoreCase) ||
             model.Contains("Canon", StringComparison.OrdinalIgnoreCase)))
        {
            return "Canon 6D";
        }

        if (string.IsNullOrWhiteSpace(make) && string.IsNullOrWhiteSpace(model))
        {
            return UnknownCamera;
        }

        // Unrecognised camera: fall back to a sanitized "Make Model" folder name
        // instead of dumping everything into Unknown Camera.
        var combined = $"{make} {model}".Trim();
        var words = combined.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        combined = string.Join(' ', words);

        return SanitizeFolderName(string.IsNullOrWhiteSpace(combined) ? UnknownCamera : combined);
    }

    public static DateTime? GetDateTaken(IReadOnlyList<MetadataExtractor.Directory> directories)
    {
        var subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        if (subIfd != null && subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var dateTaken))
        {
            return dateTaken;
        }

        var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        if (ifd0 != null && ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTime, out var dateTime))
        {
            return dateTime;
        }

        return null;
    }

    private static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }
}
