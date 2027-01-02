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

using System.IO;
using BAnalyzerCore.Ollama;

namespace BAnalyzer.Controllers;

/// <summary>
/// Keeps the journal of the outlooks the models of the AI Helper have stated.
/// </summary>
static class VerdictJournalController
{
    /// <summary>
    /// The file of the journal, next to the settings of the application.
    /// </summary>
    private const string FilePath = "verdicts.xml";

    private static VerdictJournal _journal;
    private static string _loadWarning;

    /// <summary>
    /// The journal; it is loaded when it is asked for the first time.
    /// </summary>
    public static VerdictJournal Journal => _journal ??= VerdictJournal.Load(FilePath, out _loadWarning);

    /// <summary>
    /// "True" if there is a journal, loaded or not: nothing has been recorded otherwise.
    /// </summary>
    public static bool HasJournal => _journal != null || File.Exists(FilePath);

    /// <summary>
    /// Returns what has happened to a file of the journal that could not be read, once; "null" otherwise.
    /// </summary>
    public static string TakeLoadWarning()
    {
        var result = _loadWarning;
        _loadWarning = null;
        return result;
    }
}
