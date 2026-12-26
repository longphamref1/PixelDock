using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace PixelDock.Services;

/// <summary>Copies a file with byte-level progress and mid-file cancellation, via the Win32
/// CopyFileEx that File.Copy uses internally - same speed, same preserved timestamps/attributes.
/// Needed because a single video on a memory card can be several GB: File.Copy gives no progress
/// and cannot be stopped until the whole file is done.</summary>
public static class FileCopyService
{
    private const int ProgressContinue = 0;
    private const int ProgressCancel = 1;
    private const uint CopyFileFailIfExists = 0x1;
    private const int ErrorRequestAborted = 1235;

    private delegate int CopyProgressRoutine(
        long totalFileSize, long totalBytesTransferred, long streamSize, long streamBytesTransferred,
        uint streamNumber, uint callbackReason, IntPtr sourceFile, IntPtr destinationFile, IntPtr data);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CopyFileExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CopyFileEx(
        string existingFileName, string newFileName, CopyProgressRoutine progressRoutine,
        IntPtr data, ref int cancel, uint copyFlags);

    /// <summary>Copies source to destination (which must not exist yet). onProgress receives the bytes
    /// copied so far; it is called on the copying thread, many times per file.
    /// Throws OperationCanceledException if cancelled - the partial destination file is removed.</summary>
    public static void Copy(string sourcePath, string destinationPath, Action<long>? onProgress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        CopyProgressRoutine routine = (_, transferred, _, _, _, _, _, _, _) =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ProgressCancel; // CopyFileEx deletes the partial destination itself
            }

            onProgress?.Invoke(transferred);
            return ProgressContinue;
        };

        var cancelFlag = 0;
        var succeeded = CopyFileEx(sourcePath, destinationPath, routine, IntPtr.Zero, ref cancelFlag, CopyFileFailIfExists);
        var error = Marshal.GetLastWin32Error();
        GC.KeepAlive(routine);

        if (succeeded)
        {
            return;
        }

        if (error == ErrorRequestAborted || cancellationToken.IsCancellationRequested)
        {
            // Belt and braces: never leave a half-copied file behind - a later import would see a
            // same-name file with a different size and keep both as "DSC_0001_1.MOV".
            TryDeletePartial(sourcePath, destinationPath);
            throw new OperationCanceledException(cancellationToken);
        }

        throw new IOException(new Win32Exception(error).Message, error);
    }

    private static void TryDeletePartial(string sourcePath, string destinationPath)
    {
        try
        {
            if (File.Exists(destinationPath) && new FileInfo(destinationPath).Length != new FileInfo(sourcePath).Length)
            {
                File.Delete(destinationPath);
            }
        }
        catch
        {
            // Best effort only.
        }
    }
}
