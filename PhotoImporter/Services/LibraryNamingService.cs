using System.Text.RegularExpressions;

namespace PhotoImporter.Services;

public static class LibraryNamingService
{
    private static readonly char[] Separators = { '\\', '/' };

    // Matches a level-template fragment that is EXACTLY one token, e.g. "{camera}" - used to decide
    // whether a folder level can be confidently mapped back to camera/năm/tháng/ngày/loai.
    private static readonly Regex PureTokenPattern = new(@"^\{([^{}]+)\}$", RegexOptions.Compiled);

    /// <summary>Builds a human-readable Vietnamese sentence describing a library folder, e.g.
    /// "Ảnh JPG chụp bằng Nikon D810 ngày 05 tháng 12 năm 2026", by matching each real folder
    /// level against the corresponding level in the currently configured path template.
    /// Falls back to the plain relative path when the structure can't be confidently interpreted
    /// (e.g. the folder was created under a different/older template).</summary>
    public static string BuildAutoName(string relativePath, string? pathTemplate)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return "Ảnh (thư mục gốc)";
        }

        var realSegments = relativePath.Split(Separators, StringSplitOptions.RemoveEmptyEntries);

        var effectiveTemplate = string.IsNullOrWhiteSpace(pathTemplate) ? PathTemplateResolver.DefaultTemplate : pathTemplate;
        var levelTemplates = effectiveTemplate.Split(Separators, StringSplitOptions.RemoveEmptyEntries);

        if (realSegments.Length != levelTemplates.Length)
        {
            return string.Join(" / ", realSegments);
        }

        string? cameraName = null;
        string? year = null;
        string? month = null;
        string? day = null;
        string? typeName = null;
        var extraLabels = new List<string>();

        for (var i = 0; i < levelTemplates.Length; i++)
        {
            var match = PureTokenPattern.Match(levelTemplates[i].Trim());
            var tokenKey = match.Success ? TemplateBuilderService.IdentifyToken(match.Groups[1].Value) : null;

            switch (tokenKey)
            {
                case "camera": cameraName = realSegments[i]; break;
                case "năm": year = realSegments[i]; break;
                case "tháng": month = realSegments[i]; break;
                case "ngày": day = realSegments[i]; break;
                case "loai": typeName = realSegments[i].ToUpperInvariant(); break;
                default: extraLabels.Add(realSegments[i]); break;
            }
        }

        if (cameraName == null && year == null && month == null && day == null && typeName == null)
        {
            return string.Join(" / ", realSegments);
        }

        var sentence = "Ảnh";

        if (typeName != null)
        {
            sentence += $" {typeName}";
        }

        if (cameraName != null)
        {
            sentence += $" chụp bằng {cameraName}";
        }

        if (day != null && month != null && year != null)
        {
            sentence += $" ngày {day} tháng {month} năm {year}";
        }
        else if (month != null && year != null)
        {
            sentence += $" tháng {month} năm {year}";
        }
        else if (year != null)
        {
            sentence += $" năm {year}";
        }

        if (extraLabels.Count > 0)
        {
            sentence += $" ({string.Join(" / ", extraLabels)})";
        }

        return sentence;
    }
}
