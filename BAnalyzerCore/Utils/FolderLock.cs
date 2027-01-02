//Copyright (c) 2026 Denys Dragunov, dragunovdenis@gmail.com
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
/// Says that this process is the one that writes to a folder: a file in it that is kept open until the lock is
/// disposed of, or until the process ends in whatever way.
/// </summary>
public sealed class FolderLock : IDisposable
{
    /// <summary>
    /// The code of Windows for a file that is in use by another process.
    /// </summary>
    private const int SharingViolation = 32;

    /// <summary>
    /// The code of Windows for a part of a file that is locked by another process.
    /// </summary>
    private const int LockViolation = 33;

    /// <summary>
    /// The open file.
    /// </summary>
    private readonly FileStream _file;

    /// <summary>
    /// Constructor.
    /// </summary>
    private FolderLock(FileStream file) => _file = file;

    /// <summary>
    /// Locks the given folder, which is created if there is none. Returns "null" if it is locked already, and
    /// throws if it can't be locked for another reason.
    /// </summary>
    public static FolderLock TryTake(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Directory.CreateDirectory(folder);

        try
        {
            return new FolderLock(new FileStream(Path.Combine(folder, ".lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose));
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) is SharingViolation or LockViolation)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _file.Dispose();
}
