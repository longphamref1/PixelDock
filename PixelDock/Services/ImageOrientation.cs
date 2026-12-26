using System.IO;
using System.Windows.Media.Imaging;

namespace PixelDock.Services;

/// <summary>Reads the EXIF Orientation tag (274). Cameras store portrait shots as landscape pixels
/// plus this tag; WPF's decoders ignore it, so without it portrait photos show sideways.
/// Mirrored orientations (2/4/5/7) are treated as their plain rotation - cameras don't write them.</summary>
public static class ImageOrientation
{
    public static int ReadClockwiseAngle(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return ReadClockwiseAngle(frame);
        }
        catch
        {
            return 0;
        }
    }

    public static int ReadClockwiseAngle(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is not BitmapMetadata metadata)
            {
                return 0;
            }

            object? value = null;
            foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
            {
                try
                {
                    if (metadata.ContainsQuery(query))
                    {
                        value = metadata.GetQuery(query);
                        break;
                    }
                }
                catch
                {
                    // Query not valid for this container format - try the next one.
                }
            }

            return Convert.ToInt32(value ?? 1) switch
            {
                3 or 4 => 180,
                5 or 6 => 90,
                7 or 8 => 270,
                _ => 0
            };
        }
        catch
        {
            return 0;
        }
    }

    public static Rotation ToRotation(int clockwiseAngle) => clockwiseAngle switch
    {
        90 => Rotation.Rotate90,
        180 => Rotation.Rotate180,
        270 => Rotation.Rotate270,
        _ => Rotation.Rotate0
    };
}
