using System.Globalization;
using System.IO;

namespace PixelDock.Services;

/// <summary>Vietnamese number formatting for the UI: "31,2 GB", "còn khoảng 2 phút".</summary>
public static class Format
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", Vi) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", Vi) + " MB",
        >= 1L << 10 => (bytes / 1024.0).ToString("0", Vi) + " KB",
        _ => bytes + " B"
    };

    /// <summary>Two sizes in the unit of the larger one: "5,9 / 14,5 GB".</summary>
    public static string SizePair(long done, long total)
    {
        if (total >= 1L << 30)
        {
            return $"{(done / (double)(1L << 30)).ToString("0.0", Vi)} / {(total / (double)(1L << 30)).ToString("0.0", Vi)} GB";
        }

        return $"{(done / (double)(1L << 20)).ToString("0", Vi)} / {(total / (double)(1L << 20)).ToString("0", Vi)} MB";
    }

    public static string Duration(double seconds) => seconds switch
    {
        >= 3600 => $"{(int)(seconds / 3600)} giờ {(int)(seconds % 3600 / 60)} phút",
        >= 90 => $"{(int)Math.Round(seconds / 60)} phút",
        >= 60 => "1 phút",
        _ => $"{Math.Max(1, (int)Math.Ceiling(seconds))} giây"
    };

    public static string Number(int value) => value.ToString("#,0", Vi);

    /// <summary>"D:\Ảnh · 412 GB trống", or just the path when the drive can't be read.</summary>
    public static string DestinationWithFreeSpace(string destinationRoot)
    {
        var free = FreeSpace(destinationRoot);
        return free != null ? $"{destinationRoot} · {Size(free.Value).Replace(",0 ", " ")} trống" : destinationRoot;
    }

    public static long? FreeSpace(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch
        {
            return null;
        }
    }
}
