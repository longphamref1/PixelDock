using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;
using PhotoImporter.Models;

namespace PhotoImporter.Services;

public static class TemplateBuilderService
{
    public static readonly (string Key, string Label)[] TokenDefinitions =
    {
        ("camera", "Máy ảnh"),
        ("năm", "Năm"),
        ("tháng", "Tháng"),
        ("ngày", "Ngày"),
        ("loai", "Loại ảnh")
    };

    // Characters that are always invalid in a Windows path, even accounting for
    // '\' and '/' being allowed as intentional folder separators typed by the user.
    private static readonly char[] InvalidLiteralChars = { '<', '>', ':', '"', '|', '?', '*' };

    private static readonly Regex TokenPattern = new(@"\{([^{}]+)\}", RegexOptions.Compiled);

    public static string Serialize(IEnumerable<TemplateSegment> segments)
    {
        var builder = new StringBuilder();
        foreach (var segment in segments)
        {
            builder.Append(segment.Kind == SegmentKind.Token ? $"{{{segment.TokenKey}}}" : segment.Text);
        }

        return builder.ToString();
    }

    public static ObservableCollection<TemplateSegment> Parse(string? template)
    {
        var segments = new ObservableCollection<TemplateSegment>();
        var effective = template ?? "";
        var lastIndex = 0;

        foreach (Match match in TokenPattern.Matches(effective))
        {
            if (match.Index > lastIndex)
            {
                segments.Add(TemplateSegment.CreateText(effective[lastIndex..match.Index]));
            }

            var tokenText = match.Groups[1].Value.Trim().ToLowerInvariant();
            var definition = TokenDefinitions.FirstOrDefault(d => MatchesAlias(d.Key, tokenText));

            segments.Add(definition.Key != null
                ? TemplateSegment.CreateToken(definition.Key, definition.Label)
                : TemplateSegment.CreateText(match.Value));

            lastIndex = match.Index + match.Length;
        }

        if (lastIndex < effective.Length)
        {
            segments.Add(TemplateSegment.CreateText(effective[lastIndex..]));
        }

        NormalizeSegments(segments);
        return segments;
    }

    /// <summary>Returns the token key ("camera"/"năm"/"tháng"/"ngày"/"loai") this raw {token} text
    /// refers to, or null if it doesn't match any known token.</summary>
    public static string? IdentifyToken(string rawTokenText)
    {
        var normalized = rawTokenText.Trim().ToLowerInvariant();
        foreach (var (key, _) in TokenDefinitions)
        {
            if (MatchesAlias(key, normalized))
            {
                return key;
            }
        }

        return null;
    }

    private static bool MatchesAlias(string key, string token) => key switch
    {
        "camera" => token is "camera" or "may anh" or "máy ảnh",
        "năm" => token is "nam" or "năm" or "year",
        "tháng" => token is "thang" or "tháng" or "month",
        "ngày" => token is "ngay" or "ngày" or "day",
        "loai" => token is "loai" or "loại" or "type" or "raw",
        _ => false
    };

    /// <summary>Ensures the segment list always alternates Text/Token/Text/... so there is
    /// always an editable text slot before, between, and after every dropped block.</summary>
    public static void NormalizeSegments(ObservableCollection<TemplateSegment> segments)
    {
        if (segments.Count == 0 || segments[0].Kind != SegmentKind.Text)
        {
            segments.Insert(0, TemplateSegment.CreateText());
        }

        for (var i = 0; i < segments.Count - 1; i++)
        {
            if (segments[i].Kind == SegmentKind.Token && segments[i + 1].Kind == SegmentKind.Token)
            {
                segments.Insert(i + 1, TemplateSegment.CreateText());
            }
        }

        if (segments[^1].Kind != SegmentKind.Text)
        {
            segments.Add(TemplateSegment.CreateText());
        }
    }

    public static string SanitizeLiteralText(string text) =>
        new(text.Where(c => c >= 32 && !InvalidLiteralChars.Contains(c)).ToArray());

    public static bool Validate(IEnumerable<TemplateSegment> segments, out string message)
    {
        var hasAnyContent = false;

        foreach (var segment in segments)
        {
            if (segment.Kind == SegmentKind.Token)
            {
                hasAnyContent = true;
                continue;
            }

            if (!string.IsNullOrWhiteSpace(segment.Text))
            {
                hasAnyContent = true;
            }

            var invalidChars = segment.Text.Where(c => c < 32 || InvalidLiteralChars.Contains(c)).Distinct().ToArray();
            if (invalidChars.Length > 0)
            {
                message = $"Ký tự không hợp lệ: {string.Join(' ', invalidChars)}";
                return false;
            }
        }

        if (!hasAnyContent)
        {
            message = "Chưa có khối hoặc chữ nào — ảnh sẽ lưu thẳng vào thư mục gốc.";
            return true;
        }

        message = "Hợp lệ";
        return true;
    }
}
