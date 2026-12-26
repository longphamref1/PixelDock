using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PixelDock.Services;

/// <summary>Gets a thumbnail from Windows' own thumbnail cache (what Explorer shows). Used for RAW and
/// video files: for RAW, Windows reads the small preview embedded in the file instead of decoding the
/// whole sensor image, and for video it is the only way to get a frame without a media library.</summary>
public static class ShellThumbnailService
{
    // SIIGBF flags for IShellItemImageFactory.GetImage
    private const int SiigbfResizeToFit = 0x0;
    private const int SiigbfThumbnailOnly = 0x8; // never fall back to the generic file-type icon

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string path, IntPtr bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    /// <summary>Returns a frozen thumbnail fitting in size x size pixels, or null if Windows has no
    /// thumbnail for the file (no codec installed, unreadable file, ...).</summary>
    public static BitmapSource? TryGetThumbnail(string filePath, int size)
    {
        IShellItemImageFactory? factory = null;
        var hBitmap = IntPtr.Zero;

        try
        {
            SHCreateItemFromParsingName(filePath, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out factory);

            var hr = factory.GetImage(new NativeSize { Width = size, Height = size }, SiigbfResizeToFit | SiigbfThumbnailOnly, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                return null;
            }

            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap, IntPtr.Zero, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

            // Copy the pixels out as opaque Bgr32: the shell's HBITMAP may carry an all-zero alpha
            // channel that would otherwise render as fully transparent, and a plain pixel-array
            // bitmap can be frozen and handed to the UI thread safely.
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
            var stride = converted.PixelWidth * 4;
            var pixels = new byte[stride * converted.PixelHeight];
            converted.CopyPixels(pixels, stride, 0);

            var result = BitmapSource.Create(
                converted.PixelWidth, converted.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
            result.Freeze();
            return result;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
            {
                DeleteObject(hBitmap);
            }

            if (factory != null)
            {
                Marshal.ReleaseComObject(factory);
            }
        }
    }
}
