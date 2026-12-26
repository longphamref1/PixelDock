using System.IO;
using MetadataExtractor;
using PixelDock.Models;

namespace PixelDock.Services;

public enum ImportPhase
{
    Scanning,
    Importing
}

public class ImportProgress
{
    public ImportPhase Phase { get; init; }
    public int Total { get; init; }
    public int Processed { get; init; }

    /// <summary>Set once a file has finished; null for the "now working on ..." report sent before it starts.</summary>
    public LogEntry? Entry { get; init; }

    /// <summary>The file being processed (on the reports sent before it starts and while it copies).</summary>
    public string? CurrentFileName { get; init; }
    public long CurrentFileSize { get; init; }

    /// <summary>Bytes of the current file copied so far, and the copy speed (0 until known).</summary>
    public long CurrentFileBytesCopied { get; init; }
    public double CurrentFileBytesPerSecond { get; init; }
}

public class ImportResult
{
    /// <summary>Null only when the import was stopped while still scanning (no log was started).</summary>
    public string? LogFilePath { get; init; }

    /// <summary>True when the user stopped the import; the counts cover what was done until then.</summary>
    public bool Cancelled { get; init; }
    public int Total { get; init; }
    public int Processed { get; init; }

    public int Copied { get; init; }
    public int Renamed { get; init; }
    public int Skipped { get; init; }
    public int Errors { get; init; }
    public int Videos { get; init; }
    public int Compressed { get; init; }

    /// <summary>Library folders (relative to the destination root) that received at least one new file.</summary>
    public required IReadOnlyCollection<string> UpdatedLibraryPaths { get; init; }
}

/// <summary>What the importer knows about one source file before copying it: where it came from,
/// which camera and date it belongs to. Read once (EXIF from a slow card) and reused by both the
/// preview on the import screen and the import itself.</summary>
public sealed record SourceFileFacts(
    string FullPath,
    long Length,
    string CameraFolder,
    DateTime Date,
    string FileTypeFolder,
    bool IsVideo,
    string? Note);

public enum PlannedAction
{
    New,
    Existing,
    Rename
}

/// <summary>One destination folder in an import preview.</summary>
public sealed class ImportPlanFolder
{
    public required string RelativePath { get; init; }
    public int NewCount { get; set; }
    public long NewBytes { get; set; }
    public int ExistingCount { get; set; }
    public int RenameCount { get; set; }
    public int CompressibleCount { get; set; }
}

/// <summary>Dry-run result: how many files would be copied, skipped as already there, or renamed.</summary>
public sealed class ImportPlan
{
    public required IReadOnlyList<ImportPlanFolder> Folders { get; init; }
    public int Images { get; init; }
    public int Videos { get; init; }
    public long TotalBytes { get; init; }
    public int NewCount { get; init; }
    public long NewBytes { get; init; }
    public int ExistingCount { get; init; }
    public int RenameCount { get; init; }
    public int CompressibleCount { get; init; }

    public int TotalFiles => Images + Videos;
}

public static class PhotoImportService
{
    private sealed record ImportOptions(string DestinationRoot, string PathTemplate, bool CompressJpg, int CompressJpgQuality);

    private sealed record FileOutcome(LogEntry Entry, string? DestinationDirectory);

    /// <summary>Minimum time between two byte-progress reports for the same file, so a fast local
    /// copy does not flood the UI thread with thousands of updates.</summary>
    private static readonly TimeSpan ByteProgressInterval = TimeSpan.FromMilliseconds(150);

    // ----- Reading the source -----

    /// <summary>Lists every photo/video in the source and reads camera + date for each (EXIF for
    /// photos; videos inherit the camera of the photos in the same card folder). Runs off the UI
    /// thread; reports (done, total) as it goes.</summary>
    public static Task<List<SourceFileFacts>> ReadSourceAsync(
        string sourceFolder, IProgress<(int Done, int Total)>? progress, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var files = ScanSource(sourceFolder, cancellationToken);
            progress?.Report((0, files.Count));

            var cameraBySourceFolder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var facts = new List<SourceFileFacts>(files.Count);
            var lastReport = Environment.TickCount64;

            for (var i = 0; i < files.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                facts.Add(ReadFacts(files[i], cameraBySourceFolder));

                if (Environment.TickCount64 - lastReport > 120 || i == files.Count - 1)
                {
                    lastReport = Environment.TickCount64;
                    progress?.Report((i + 1, files.Count));
                }
            }

            return facts;
        }, cancellationToken);
    }

    /// <summary>Works out, without touching anything, where each file would go and whether it is
    /// new, already there (same name and size) or would be renamed. Cheap (no EXIF reads), so it
    /// can be re-run whenever the folder structure changes.</summary>
    public static ImportPlan BuildPlan(IReadOnlyList<SourceFileFacts> facts, string destinationRoot, string pathTemplate)
    {
        var folders = new Dictionary<string, ImportPlanFolder>(StringComparer.OrdinalIgnoreCase);
        var order = new List<ImportPlanFolder>();
        int images = 0, videos = 0, newCount = 0, existing = 0, renames = 0, compressible = 0;
        long totalBytes = 0, newBytes = 0;

        foreach (var fact in facts)
        {
            if (fact.IsVideo) videos++; else images++;
            totalBytes += fact.Length;

            var destinationDirectory = GetDestinationDirectory(fact, destinationRoot, pathTemplate);
            var relative = Path.GetRelativePath(destinationRoot, destinationDirectory);
            if (relative == ".")
            {
                relative = "";
            }

            if (!folders.TryGetValue(relative, out var folder))
            {
                folder = new ImportPlanFolder { RelativePath = relative };
                folders[relative] = folder;
                order.Add(folder);
            }

            var candidate = Path.Combine(destinationDirectory, Path.GetFileName(fact.FullPath));
            PlannedAction action;
            try
            {
                action = !File.Exists(candidate) ? PlannedAction.New
                    : new FileInfo(candidate).Length == fact.Length ? PlannedAction.Existing
                    : PlannedAction.Rename;
            }
            catch
            {
                action = PlannedAction.New;
            }

            switch (action)
            {
                case PlannedAction.New:
                    folder.NewCount++; folder.NewBytes += fact.Length; newCount++; newBytes += fact.Length;
                    break;
                case PlannedAction.Rename:
                    folder.RenameCount++; folder.NewBytes += fact.Length; renames++; newBytes += fact.Length;
                    break;
                default:
                    folder.ExistingCount++; existing++;
                    break;
            }

            if (JpgCompressionService.CompressibleExtensions.Contains(Path.GetExtension(fact.FullPath).ToLowerInvariant()))
            {
                folder.CompressibleCount++;
                compressible++;
            }
        }

        return new ImportPlan
        {
            Folders = order,
            Images = images,
            Videos = videos,
            TotalBytes = totalBytes,
            NewCount = newCount,
            NewBytes = newBytes,
            ExistingCount = existing,
            RenameCount = renames,
            CompressibleCount = compressible
        };
    }

    // ----- Import -----

    /// <summary>Runs the import. Pass the facts from <see cref="ReadSourceAsync"/> to skip re-reading
    /// the source; with null the source is scanned here. Cancelling stops it - even in the middle of
    /// copying a large file, whose partial copy is removed - and returns Cancelled = true instead of throwing.</summary>
    public static async Task<ImportResult> RunAsync(
        string sourceFolder,
        string destinationRoot,
        string pathTemplate,
        bool compressJpg,
        int compressJpgQuality,
        IReadOnlyList<SourceFileFacts>? knownFacts,
        IProgress<ImportProgress> progress,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<SourceFileFacts> facts;
        if (knownFacts != null)
        {
            facts = knownFacts;
        }
        else
        {
            progress.Report(new ImportProgress { Phase = ImportPhase.Scanning });
            try
            {
                facts = await ReadSourceAsync(sourceFolder, null, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return new ImportResult { Cancelled = true, UpdatedLibraryPaths = Array.Empty<string>() };
            }
        }

        var options = new ImportOptions(destinationRoot, pathTemplate, compressJpg, compressJpgQuality);
        var updatedLibraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var total = facts.Count;
        int processed = 0, copied = 0, renamed = 0, skipped = 0, errors = 0, videos = 0, compressed = 0;
        var cancelled = false;

        using var logWriter = new ImportLogWriter(destinationRoot);
        logWriter.WriteHeader(sourceFolder, destinationRoot);

        try
        {
            foreach (var fact in facts)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var fileName = Path.GetFileName(fact.FullPath);
                var processedSoFar = processed;

                progress.Report(new ImportProgress
                {
                    Phase = ImportPhase.Importing,
                    Total = total,
                    Processed = processedSoFar,
                    CurrentFileName = fileName,
                    CurrentFileSize = fact.Length
                });

                var copyStopwatch = System.Diagnostics.Stopwatch.StartNew();
                var lastReportAt = TimeSpan.Zero;
                void OnBytesCopied(long bytesCopied)
                {
                    var elapsed = copyStopwatch.Elapsed;
                    if (elapsed - lastReportAt < ByteProgressInterval && bytesCopied < fact.Length)
                    {
                        return;
                    }

                    lastReportAt = elapsed;
                    progress.Report(new ImportProgress
                    {
                        Phase = ImportPhase.Importing,
                        Total = total,
                        Processed = processedSoFar,
                        CurrentFileName = fileName,
                        CurrentFileSize = fact.Length,
                        CurrentFileBytesCopied = bytesCopied,
                        CurrentFileBytesPerSecond = elapsed.TotalSeconds > 0.2 ? bytesCopied / elapsed.TotalSeconds : 0
                    });
                }

                var outcome = await Task.Run(
                    () => ImportOneFile(fact, options, OnBytesCopied, cancellationToken),
                    cancellationToken);
                var entry = outcome.Entry;
                logWriter.WriteEntry(entry);

                switch (entry.Status)
                {
                    case ImportStatus.Copied: copied++; break;
                    case ImportStatus.Renamed: renamed++; break;
                    case ImportStatus.Skipped: skipped++; break;
                    case ImportStatus.Error: errors++; break;
                }

                if (entry.CompressedCopyCreated)
                {
                    compressed++;
                }

                if ((entry.Status is ImportStatus.Copied or ImportStatus.Renamed) && outcome.DestinationDirectory != null)
                {
                    updatedLibraries.Add(Path.GetRelativePath(destinationRoot, outcome.DestinationDirectory));
                    if (fact.IsVideo)
                    {
                        videos++;
                    }
                }

                processed++;
                progress.Report(new ImportProgress { Phase = ImportPhase.Importing, Total = total, Processed = processed, Entry = entry });
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            logWriter.WriteCancelled(processed, total);
        }
        finally
        {
            logWriter.WriteSummary(total, copied, renamed, skipped, errors);
        }

        return new ImportResult
        {
            LogFilePath = logWriter.LogFilePath,
            Cancelled = cancelled,
            Total = total,
            Processed = processed,
            Copied = copied,
            Renamed = renamed,
            Skipped = skipped,
            Errors = errors,
            Videos = videos,
            Compressed = compressed,
            UpdatedLibraryPaths = updatedLibraries
        };
    }

    /// <summary>Lists every photo and video under the source, photos first (videos take their
    /// camera from photos read earlier in the same folder).</summary>
    private static List<FileInfo> ScanSource(string sourceFolder, CancellationToken cancellationToken)
    {
        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            // A card/drive root contains "System Volume Information", which throws
            // UnauthorizedAccessException and would abort the whole scan without this.
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System
        };

        var images = new List<FileInfo>();
        var videos = new List<FileInfo>();

        foreach (var file in new DirectoryInfo(sourceFolder).EnumerateFiles("*", enumerationOptions))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (MediaExtensions.IsImage(file.FullName))
            {
                images.Add(file);
            }
            else if (MediaExtensions.IsVideo(file.FullName))
            {
                videos.Add(file);
            }
        }

        images.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.FullName, b.FullName));
        videos.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.FullName, b.FullName));
        images.AddRange(videos);
        return images;
    }

    private static SourceFileFacts ReadFacts(FileInfo file, Dictionary<string, string> cameraBySourceFolder)
    {
        var filePath = file.FullName;
        var sourceFolder = Path.GetDirectoryName(filePath) ?? "";
        var isVideo = MediaExtensions.IsVideo(filePath);
        var cameraFolder = CameraNameResolver.UnknownCamera;
        DateTime? dateTaken = null;
        string? note = null;

        if (isVideo)
        {
            // Videos carry no EXIF camera model: use the camera of the photos in the same card folder
            // (cameras write photos and videos into the same DCIM\xxxNIKON-style folder). The date
            // falls back to the file's modified time, which the camera sets when the clip is saved.
            if (cameraBySourceFolder.TryGetValue(sourceFolder, out var inferredCamera))
            {
                cameraFolder = inferredCamera;
                note = "Tên máy lấy từ ảnh cùng thư mục";
            }
            else
            {
                note = "Video: không xác định được máy quay (không có ảnh cùng thư mục nguồn)";
            }
        }
        else
        {
            try
            {
                var directories = ImageMetadataReader.ReadMetadata(filePath);
                cameraFolder = CameraNameResolver.Resolve(directories);
                dateTaken = CameraNameResolver.GetDateTaken(directories);
            }
            catch (Exception)
            {
                // No readable metadata (e.g. plain PNG) - unknown camera / file date.
            }

            if (cameraFolder != CameraNameResolver.UnknownCamera)
            {
                cameraBySourceFolder.TryAdd(sourceFolder, cameraFolder);
            }
        }

        DateTime effectiveDate;
        try
        {
            effectiveDate = dateTaken ?? file.LastWriteTime;
        }
        catch
        {
            effectiveDate = DateTime.Now;
        }

        long length;
        try
        {
            length = file.Length;
        }
        catch
        {
            length = 0;
        }

        return new SourceFileFacts(filePath, length, cameraFolder, effectiveDate,
            PathTemplateResolver.ClassifyFileType(filePath), isVideo, note);
    }

    private static string GetDestinationDirectory(SourceFileFacts fact, string destinationRoot, string pathTemplate)
    {
        var context = new TemplateContext(fact.CameraFolder, fact.Date, fact.FileTypeFolder);
        var resolvedRelativePath = PathTemplateResolver.Resolve(pathTemplate, context);
        var segments = PathTemplateResolver.SplitIntoSanitizedSegments(resolvedRelativePath);
        return Path.Combine(new[] { destinationRoot }.Concat(segments).ToArray());
    }

    private static FileOutcome ImportOneFile(
        SourceFileFacts fact, ImportOptions options, Action<long> onBytesCopied, CancellationToken cancellationToken)
    {
        var filePath = fact.FullPath;
        var fileName = Path.GetFileName(filePath);

        try
        {
            var destinationDirectory = GetDestinationDirectory(fact, options.DestinationRoot, options.PathTemplate);
            System.IO.Directory.CreateDirectory(destinationDirectory);

            var (decision, destinationPath) = ResolveDestination(destinationDirectory, fileName, filePath);

            var shouldCompress = options.CompressJpg &&
                JpgCompressionService.CompressibleExtensions.Contains(Path.GetExtension(filePath).ToLowerInvariant());

            if (decision == DestinationDecision.Skip)
            {
                // The original is already there from a previous import, but if compression was
                // turned on afterwards it may not have a "Nén" companion yet - backfill it here so
                // simply re-running the import is enough to catch up, without re-copying originals.
                var skipMessage = CombineMessages(fact.Note, "Đã có, cùng dung lượng");
                var skipCompressed = false;
                if (shouldCompress)
                {
                    skipMessage = AppendCompressedCopy(destinationPath, destinationDirectory, options.CompressJpgQuality, skipMessage, out skipCompressed);
                }

                return new FileOutcome(new LogEntry
                {
                    FileName = fileName,
                    Status = ImportStatus.Skipped,
                    CameraFolder = fact.CameraFolder,
                    SourcePath = filePath,
                    Destination = destinationPath,
                    Message = skipMessage,
                    FileSize = fact.Length,
                    CompressedCopyCreated = skipCompressed
                }, destinationDirectory);
            }

            FileCopyService.Copy(filePath, destinationPath, onBytesCopied, cancellationToken);

            var message = decision == DestinationDecision.Rename
                ? CombineMessages(fact.Note, $"→ {Path.GetFileName(destinationPath)}")
                : fact.Note;

            var createdCompressed = false;
            if (shouldCompress)
            {
                // Compress from the copy that just landed on the local disk instead of the source,
                // so the (slow) memory card is read only once per file.
                message = AppendCompressedCopy(destinationPath, destinationDirectory, options.CompressJpgQuality, message, out createdCompressed);
            }

            return new FileOutcome(new LogEntry
            {
                FileName = fileName,
                Status = decision == DestinationDecision.Rename ? ImportStatus.Renamed : ImportStatus.Copied,
                CameraFolder = fact.CameraFolder,
                SourcePath = filePath,
                Destination = destinationPath,
                Message = message,
                FileSize = fact.Length,
                CompressedCopyCreated = createdCompressed
            }, destinationDirectory);
        }
        catch (OperationCanceledException)
        {
            throw; // the user pressed Stop - not a per-file error
        }
        catch (Exception ex)
        {
            return new FileOutcome(new LogEntry
            {
                FileName = fileName,
                Status = ImportStatus.Error,
                SourcePath = filePath,
                Message = ex.Message,
                FileSize = fact.Length
            }, null);
        }
    }

    private static string? CombineMessages(string? first, string? second)
    {
        if (string.IsNullOrEmpty(first))
        {
            return second;
        }

        return string.IsNullOrEmpty(second) ? first : $"{first}; {second}";
    }

    /// <summary>Adds a compressed copy of an imported JPG into a "Nén" subfolder next to the
    /// original (which is left untouched). Never fails the import - a compression error is folded
    /// into the log message instead, since the original file was already copied successfully.</summary>
    private static string? AppendCompressedCopy(
        string importedFilePath, string destinationDirectory, int quality, string? existingMessage, out bool created)
    {
        var compressedPath = Path.Combine(
            destinationDirectory, JpgCompressionService.CompressedSubfolderName, Path.GetFileName(importedFilePath));
        string note;
        created = false;

        try
        {
            if (File.Exists(compressedPath))
            {
                note = "Bản nén đã có";
            }
            else
            {
                JpgCompressionService.CompressTo(importedFilePath, compressedPath, quality);
                note = $"+ bản nén {quality}%";
                created = true;
            }
        }
        catch (Exception ex)
        {
            note = $"Không tạo được bản nén: {ex.Message}";
        }

        return CombineMessages(existingMessage, note);
    }

    private enum DestinationDecision
    {
        CopyDirect,
        Rename,
        Skip
    }

    private static (DestinationDecision Decision, string Path) ResolveDestination(
        string destinationDirectory, string fileName, string sourceFilePath)
    {
        var candidate = Path.Combine(destinationDirectory, fileName);
        if (!File.Exists(candidate))
        {
            return (DestinationDecision.CopyDirect, candidate);
        }

        // Same name already exists - treat it as a duplicate only if the size also matches,
        // so two different photos that happen to share a file name are never silently skipped.
        var sourceLength = new FileInfo(sourceFilePath).Length;
        var existingLength = new FileInfo(candidate).Length;
        if (sourceLength == existingLength)
        {
            return (DestinationDecision.Skip, candidate);
        }

        var nameOnly = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);

        var counter = 1;
        string renamed;
        do
        {
            renamed = Path.Combine(destinationDirectory, $"{nameOnly}_{counter}{extension}");
            counter++;
        } while (File.Exists(renamed));

        return (DestinationDecision.Rename, renamed);
    }
}
