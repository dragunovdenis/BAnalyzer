//Copyright (c) 2025 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

namespace BAnalyzerCore.Utils;

/// <summary>
/// Facilitates operations with file system.
/// </summary>
internal static class FileSystemUtils
{
    /// <summary>
    /// Extension of the temporary files written by <see cref="WriteAtomically"/>.
    /// </summary>
    public const string TemporaryExtension = ".tmp";

    /// <summary>
    /// Atomically (re)writes the file with the given <paramref name="filePath"/> (creating its folder if needed):
    /// <paramref name="write"/> writes the content to the temporary file with the given path, which then replaces the target one.
    /// The temporary file does not exist when <paramref name="write"/> is called and does not remain on disk if it fails.
    /// </summary>
    public static void WriteAtomically(string filePath, Action<string> write)
    {
        var fullPath = Path.GetFullPath(filePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var tempPath = fullPath + TemporaryExtension;
        // The file could remain from a previous attempt if the application was terminated.
        File.Delete(tempPath);

        try
        {
            write(tempPath);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    /// <summary>
    /// Moves (or, failing that, copies) the given unreadable file aside so that it is not overwritten when its data is
    /// saved again. Never throws; returns a sentence for the user saying what has become of the file.
    /// </summary>
    public static string SetUnreadableFileAside(string filePath)
    {
        try
        {
            var fullPath = Path.GetFullPath(filePath);
            var directory = Path.GetDirectoryName(fullPath) ?? string.Empty;
            var name = Path.GetFileNameWithoutExtension(fullPath);
            var extension = Path.GetExtension(fullPath);
            var stem = Path.Combine(directory, $"{name}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}");

            var backup = stem + extension;

            for (var i = 1; File.Exists(backup); i++)
                backup = $"{stem}-{i}{extension}";

            try
            {
                File.Move(fullPath, backup);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                File.Copy(fullPath, backup);
            }

            return $"The old file was preserved as \"{backup}\".";
        }
        catch (Exception)
        {
            return "The old file could not be preserved and will be overwritten.";
        }
    }

    /// <summary>
    /// Deletes the given file (if it exists) ignoring possible file system errors.
    /// </summary>
    private static void TryDeleteFile(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /*ignore*/ }
    }
}