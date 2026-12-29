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
/// Loads the settings of an application so that settings which can't be read are never lost silently.
/// </summary>
public static class SettingsFile
{
    /// <summary>
    /// Returns the settings stored in the given file (see <see cref="DataContractSerializationUtils.SaveToFile"/>)
    /// or the default ones if the file does not exist or can't be read. In the latter case the file is set aside,
    /// so that saving the settings does not overwrite it.
    /// </summary>
    /// <param name="filePath">Path to the file.</param>
    /// <param name="warning">What the user should know about a file that can't be read; "null" otherwise.</param>
    public static T Load<T>(string filePath, out string warning) where T : class, new()
    {
        warning = null;

        if (!File.Exists(filePath))
            return new T();

        string problem;

        try
        {
            if (DataContractSerializationUtils.LoadFromFile<T>(filePath) is { } result)
                return result;

            problem = "The file contains no settings.";
        }
        catch (Exception e)
        {
            problem = e.Message;
        }

        warning = $"The settings in \"{Path.GetFullPath(filePath)}\" could not be loaded: {problem}" +
                  Environment.NewLine + "The default settings are used. " +
                  FileSystemUtils.SetUnreadableFileAside(filePath);

        return new T();
    }
}
