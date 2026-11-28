using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Aurix.Desktop.Services;

/// <summary>Creates a new approved .txt file in Desktop or Documents only.</summary>
public static class DesktopFileService
{
    private static readonly Regex AllowedFileName = new(
        @"\A[A-Za-z0-9][A-Za-z0-9 _().-]{0,79}\.txt\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly HashSet<string> ReservedDeviceNames = new(
        new[] { "CON", "PRN", "AUX", "NUL" }
            .Concat(Enumerable.Range(1, 9).Select(index => "COM" + index))
            .Concat(Enumerable.Range(1, 9).Select(index => "LPT" + index)),
        StringComparer.OrdinalIgnoreCase);

    public static bool IsSupportedFolder(string? folderName)
        => folderName is not null &&
           (folderName.Equals("Desktop", StringComparison.OrdinalIgnoreCase) ||
            folderName.Equals("Documents", StringComparison.OrdinalIgnoreCase));

    public static bool IsCredentialLikeFileName(string? fileName)
        => !string.IsNullOrWhiteSpace(fileName) &&
           Regex.IsMatch(fileName, @"\b(passwords?|passcodes?|credentials?|tokens?|secrets?|recovery(?: codes?)?|private[ _-]?keys?)\b",
               RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsAllowedFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 84 ||
            !AllowedFileName.IsMatch(fileName))
            return false;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        return !string.IsNullOrWhiteSpace(stem) &&
            string.Equals(stem, stem.TrimEnd(' ', '.'), StringComparison.Ordinal) &&
            !ReservedDeviceNames.Contains(stem);
    }

    public static bool TryResolveFolderPath(string folderName, out string fullPath)
    {
        fullPath = string.Empty;
        if (!IsSupportedFolder(folderName))
            return false;
        try
        {
            var root = folderName.Equals("Desktop", StringComparison.OrdinalIgnoreCase)
                ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(root))
                return false;
            root = Path.GetFullPath(root);
            if (!Directory.Exists(root))
                return false;
            fullPath = root;
            return true;
        }
        catch { return false; }
    }

    public static DesktopUiActionResult ListTextFiles(string folderName, CancellationToken cancellationToken)
    {
        if (!TryResolveFolderPath(folderName, out var root))
            return new(false, "AURIX can list text files only in your existing Desktop or Documents folder.");
        try
        {
            var files = Directory.EnumerateFiles(root, "*.txt", SearchOption.TopDirectoryOnly)
                .Take(101)
                .Select(path =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var info = new FileInfo(path);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                        return null;
                    return $"{info.Name} — {info.Length:N0} bytes — modified {info.LastWriteTime}";
                })
                .Where(line => line is not null)
                .Cast<string>()
                .ToArray();
            if (files.Length == 0)
                return new(true, $"There are no .txt files in your {folderName} folder.");
            var limited = files.Take(100).ToArray();
            var output = $"Text files in your {folderName} folder:" + Environment.NewLine + string.Join(Environment.NewLine, limited);
            if (files.Length > 100)
                output += Environment.NewLine + "Only the first 100 text files are shown.";
            return new(true, output);
        }
        catch (OperationCanceledException) { throw; }
        catch (UnauthorizedAccessException)
        {
            return new(false, $"Windows did not allow AURIX to list your {folderName} folder.");
        }
        catch (IOException ex)
        {
            return new(false, "AURIX could not list text files: " + ex.Message);
        }
    }

    public static DesktopUiActionResult ReadTextFile(
        string folderName, string fileName, Func<string, bool>? requestApproval, CancellationToken cancellationToken)
    {
        if (!IsAllowedFileName(fileName))
            return new(false, "AURIX can read only simple .txt filenames inside Desktop or Documents.");
        if (IsCredentialLikeFileName(fileName))
            return new(false, "AURIX will not read a file whose name suggests it may contain credentials or secrets.");
        if (IsCredentialLikeFileName(fileName))
            return new(false, "AURIX will not read a file whose name suggests it may contain credentials or secrets.");
        if (!TryResolveTargetPath(folderName, fileName, out var path) || !File.Exists(path))
            return new(false, $"AURIX could not find {fileName} in your {folderName} folder.");

        try
        {
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                return new(false, "AURIX will not follow a shortcut or reparse point when reading files.");
            if (info.Length > 64 * 1024)
                return new(false, "AURIX limits one text-file read to 64 KB. Open a smaller file or split it into sections.");
            var prompt = $"Approve reading this text file?\n\nFolder: {folderName}\nFile: {path}\nSize: {info.Length:N0} bytes\n\nAURIX will display the contents in this app. It will not upload the file or change it.";
            if (requestApproval is null || !requestApproval(prompt))
                return new(false, "File reading was declined. The file was not opened.");

            cancellationToken.ThrowIfCancellationRequested();
            var refreshedInfo = new FileInfo(path);
            if (!refreshedInfo.Exists || (refreshedInfo.Attributes & FileAttributes.ReparsePoint) != 0 ||
                refreshedInfo.Length > 64 * 1024)
                return new(false, "The file changed after approval. AURIX stopped without reading it.");
            var text = File.ReadAllText(path, new UTF8Encoding(false, true));
            if (text.Any(ch => char.IsControl(ch) && ch is not ('\r' or '\n' or '\t')))
                return new(false, "AURIX stopped because this file contains non-text control characters.");
            if (text.Length > 16_000)
                text = text[..16_000] + Environment.NewLine + "[The display was limited to 16,000 characters.]";
            return new(true, $"Contents of {fileName}:{Environment.NewLine}{Environment.NewLine}{text}");
        }
        catch (OperationCanceledException) { throw; }
        catch (DecoderFallbackException)
        {
            return new(false, "AURIX could not read this file as valid UTF-8 text.");
        }
        catch (UnauthorizedAccessException)
        {
            return new(false, "Windows did not allow AURIX to read this file. No permission was bypassed.");
        }
        catch (IOException ex)
        {
            return new(false, "AURIX could not read the text file: " + ex.Message);
        }
    }
    public static bool TryResolveTargetPath(string folderName, string fileName, out string fullPath)
    {
        fullPath = string.Empty;
        if (!IsSupportedFolder(folderName) || !IsAllowedFileName(fileName))
            return false;

        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var root = folderName.Equals("Desktop", StringComparison.OrdinalIgnoreCase)
                ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(root))
                root = Path.Combine(profile, folderName);

            root = Path.GetFullPath(root);
            var candidate = Path.GetFullPath(Path.Combine(root, fileName));
            var rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(root))
                return false;

            fullPath = candidate;
            return true;
        }
        catch { return false; }
    }

    public static DesktopUiActionResult CreateTextFile(
        string folderName, string fileName, string content,
        Func<string, bool>? requestApproval, CancellationToken cancellationToken)
    {
        if (content.Length > 4_000)
            return new(false, "AURIX limits a new text file to 4,000 characters.");
        if (content.Any(ch => char.IsControl(ch) && ch is not ('\r' or '\n' or '\t')))
            return new(false, "The text contains unsupported control characters.");
        if (!TryResolveTargetPath(folderName, fileName, out var path))
            return new(false, "AURIX can create only a simple new .txt file inside your Desktop or Documents folder.");

        cancellationToken.ThrowIfCancellationRequested();
        var preview = content.Length > 320 ? content[..320] + "…" : content;
        var prompt = $"Approve creating a new text file?{Environment.NewLine}{Environment.NewLine}" +
            $"Folder: {folderName}{Environment.NewLine}File: {path}{Environment.NewLine}{Environment.NewLine}" +
            $"Content:{Environment.NewLine}{Environment.NewLine}“{preview}”{Environment.NewLine}{Environment.NewLine}" +
            "AURIX will not overwrite an existing file or submit the contents anywhere.";
        if (requestApproval is null || !requestApproval(prompt))
            return new(false, "File creation was declined. No file was created.");

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(content);
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            var info = new FileInfo(path);
            return info.Exists && info.Length == bytes.Length
                ? new(true, $"Created and verified {Path.GetFileName(path)} in your {folderName} folder. Existing files are never overwritten.")
                : new(false, "Windows created the file, but AURIX could not verify its final size.");
        }
        catch (IOException) when (File.Exists(path))
        {
            return new(false, $"A file named {fileName} already exists in {folderName}. AURIX did not overwrite it.");
        }
        catch (UnauthorizedAccessException)
        {
            return new(false, $"Windows did not allow AURIX to create {fileName} in {folderName}. No permission was bypassed.");
        }
        catch (IOException ex)
        {
            return new(false, $"AURIX could not create the new text file: {ex.Message}");
        }
    }
}
