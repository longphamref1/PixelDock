using System.Text.RegularExpressions;

namespace PixelDock.Services;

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

        var isVideoFolder = typeName == "VIDEO";
        var sentence = isVideoFolder ? "Video" : "Ảnh";

        if (typeName != null && !isVideoFolder)
        {
            sentence += $" {typeName}";
        }

        if (cameraName != null)
        {
            sentence += isVideoFolder ? $" quay bằng {cameraName}" : $" chụp bằng {cameraName}";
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

    /// <summary>Labels for the sidebar tree: the group (camera, else the first folder) and a short
    /// line for the folder inside it, e.g. ("Nikon D810", "24/12/2026 · RAW").</summary>
    public static (string Group, string Short) BuildTreeLabels(string relativePath, string? pathTemplate)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return ("Thư mục gốc", "Ảnh ở thư mục gốc");
        }

        var realSegments = relativePath.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        var effectiveTemplate = string.IsNullOrWhiteSpace(pathTemplate) ? PathTemplateResolver.DefaultTemplate : pathTemplate;
        var levelTemplates = effectiveTemplate.Split(Separators, StringSplitOptions.RemoveEmptyEntries);

        string? camera = null, year = null, month = null, day = null, type = null;
        var extras = new List<string>();

        if (realSegments.Length == levelTemplates.Length)
        {
            for (var i = 0; i < levelTemplates.Length; i++)
            {
                var level = levelTemplates[i].Trim();
                var match = PureTokenPattern.Match(level);
                var key = match.Success ? TemplateBuilderService.IdentifyToken(match.Groups[1].Value) : null;
                switch (key)
                {
                    case "camera": camera = realSegments[i]; break;
                    case "năm": year = realSegments[i]; break;
                    case "tháng": month = realSegments[i]; break;
                    case "ngày": day = realSegments[i]; break;
                    case "loai": type = realSegments[i]; break;
                    default:
                        // "{năm}-{tháng}-{ngày}" style level: try to read it as a date.
                        if (TryParseDateLevel(level, realSegments[i], out var y, out var m, out var d))
                        {
                            year = y; month = m; day = d;
                        }
                        else
                        {
                            extras.Add(realSegments[i]);
                        }
                        break;
                }
            }
        }
        else
        {
            extras.AddRange(realSegments);
        }

        string group;
        if (camera != null)
        {
            group = camera;
        }
        else if (extras.Count > 0 && year == null)
        {
            group = extras[0];
            extras.RemoveAt(0);
        }
        else
        {
            group = year ?? "Khác";
        }

        var parts = new List<string>();
        if (day != null && month != null && year != null) parts.Add($"{day}/{month}/{year}");
        else if (month != null && year != null) parts.Add($"{month}/{year}");
        else if (year != null && camera != null) parts.Add(year);
        parts.AddRange(extras);
        if (type != null) parts.Add(type);

        return (group, parts.Count > 0 ? string.Join(" · ", parts) : relativePath);
    }

    private static readonly Regex DateLevelToken = new(@"\{([^{}]+)\}", RegexOptions.Compiled);

    private static bool TryParseDateLevel(string levelTemplate, string realSegment, out string? year, out string? month, out string? day)
    {
        year = month = day = null;
        var keys = new List<string>();
        var pattern = "^" + DateLevelToken.Replace(Regex.Escape(levelTemplate).Replace(@"\{", "{").Replace(@"\}", "}"), m =>
        {
            var key = TemplateBuilderService.IdentifyToken(m.Groups[1].Value);
            if (key is not ("năm" or "tháng" or "ngày"))
            {
                return m.Value;
            }
            keys.Add(key);
            return key == "năm" ? @"(\d{4})" : @"(\d{2})";
        }) + "$";

        if (keys.Count == 0)
        {
            return false;
        }

        var match = Regex.Match(realSegment, pattern);
        if (!match.Success)
        {
            return false;
        }

        for (var i = 0; i < keys.Count; i++)
        {
            var value = match.Groups[i + 1].Value;
            switch (keys[i])
            {
                case "năm": year = value; break;
                case "tháng": month = value; break;
                case "ngày": day = value; break;
            }
        }

        return true;
    }
}
