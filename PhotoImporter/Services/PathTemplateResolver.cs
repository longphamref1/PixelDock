using System.IO;
using System.Text.RegularExpressions;

namespace PhotoImporter.Services;

public sealed record TemplateContext(string CameraFolder, DateTime Date, string FileTypeFolder);

public static class PathTemplateResolver
{
    public const string DefaultTemplate = "{camera}\\{năm}-{tháng}-{ngày}";

    private static readonly string[] RawExtensions = { ".nef", ".cr2", ".cr3", ".dng" };

    private static readonly (string[] Aliases, Func<TemplateContext, string> Resolve)[] Tokens =
    {
        (new[] { "camera", "may anh", "máy ảnh" }, ctx => ctx.CameraFolder),
        (new[] { "nam", "năm", "year" }, ctx => ctx.Date.Year.ToString("0000")),
        (new[] { "thang", "tháng", "month" }, ctx => ctx.Date.Month.ToString("00")),
        (new[] { "ngay", "ngày", "day" }, ctx => ctx.Date.Day.ToString("00")),
        (new[] { "loai", "loại", "type", "raw" }, ctx => ctx.FileTypeFolder)
    };

    private static readonly Regex TokenPattern = new(@"\{([^{}]+)\}", RegexOptions.Compiled);

    /// <summary>Classifies a file as "RAW" (NEF/CR2/CR3/DNG) or "JPG" (everything else, incl. JPEG/PNG/TIFF).</summary>
    public static string ClassifyFileType(string filePath)
    {
        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        return RawExtensions.Contains(extension) ? "RAW" : "JPG";
    }

    /// <summary>Replaces {camera}/{năm}/{tháng}/{ngày}/{loai} tokens with actual values. Unknown tokens are left untouched.</summary>
    public static string Resolve(string? template, TemplateContext context)
    {
        var effectiveTemplate = string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template;

        return TokenPattern.Replace(effectiveTemplate, match =>
        {
            var token = match.Groups[1].Value.Trim().ToLowerInvariant();
            foreach (var (aliases, resolve) in Tokens)
            {
                if (aliases.Contains(token))
                {
                    return resolve(context);
                }
            }

            return match.Value;
        });
    }

    /// <summary>Splits a resolved template (which may contain \ or / separators) into sanitized folder segments.</summary>
    public static string[] SplitIntoSanitizedSegments(string resolvedPath)
    {
        var normalized = resolvedPath.Replace('/', '\\');
        var segments = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var invalidChars = Path.GetInvalidFileNameChars();

        return segments
            .Select(segment => new string(segment.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray()))
            .ToArray();
    }
}
