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


using System.Runtime.Serialization;
using BAnalyzerCore.Utils;
using FluentAssertions;

namespace BAnalyzerCoreTest;

/// <summary>
/// Tests of saving and loading of objects and settings.
/// </summary>
[TestClass]
public class SettingsFileTest
{
    [DataContract(Namespace = "")]
    public class Settings
    {
        [DataMember] public string Name { get; set; } = "default";

        [DataMember] public object Extra { get; set; }
    }

    private string _folder;

    private string FilePath => Path.Combine(_folder, "sub", "settings.xml");

    [TestInitialize]
    public void Initialize() => _folder = Directory.CreateTempSubdirectory("SettingsFileTest").FullName;

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_folder, recursive: true);

    [TestMethod]
    public void SavedSettingsAreLoaded()
    {
        DataContractSerializationUtils.SaveToFile(FilePath, new Settings { Name = "Ünï – ₿ <&>" });
        DataContractSerializationUtils.SaveToFile(FilePath, new Settings { Name = "ü" });

        var result = SettingsFile.Load<Settings>(FilePath, out var warning);

        result.Name.Should().Be("ü");
        warning.Should().BeNull();
        Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Should().Equal(FilePath);
    }

    [TestMethod]
    public void FormatOfTheFileIsThatOfTheSerializedText()
    {
        var settings = new Settings { Name = "Ünï – ₿ <&>\r\n" };
        DataContractSerializationUtils.SaveToFile(FilePath, settings);
        var expected = Path.Combine(_folder, "expected.xml");
        File.WriteAllText(expected, DataContractSerializationUtils.Serialize(settings));

        File.ReadAllBytes(FilePath).Should().Equal(File.ReadAllBytes(expected));
    }

    [TestMethod]
    public void FailedSavingKeepsThePreviousVersion()
    {
        DataContractSerializationUtils.SaveToFile(FilePath, new Settings { Name = "old" });

        // The serializer does not know the type of the second member, which it finds out after writing the first one.
        var saving = () => DataContractSerializationUtils.SaveToFile(FilePath,
            new Settings { Name = "new", Extra = new StringWriter() });

        saving.Should().Throw<SerializationException>();
        SettingsFile.Load<Settings>(FilePath, out _).Name.Should().Be("old");
        Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Should().Equal(FilePath);
    }

    [TestMethod]
    public void MissingFileMeansDefaultSettingsWithoutAWarning()
    {
        SettingsFile.Load<Settings>(FilePath, out var warning).Name.Should().Be("default");
        warning.Should().BeNull();
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("<Settings><Name>cut o")]
    [DataRow("<Other/>")]
    [DataRow("""<Settings i:nil="true" xmlns:i="http://www.w3.org/2001/XMLSchema-instance"/>""")]
    public void UnreadableFileIsSetAside(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);

        var result = SettingsFile.Load<Settings>(FilePath, out var warning);
        DataContractSerializationUtils.SaveToFile(FilePath, result);

        result.Name.Should().Be("default");
        var backup = Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "settings.corrupt-*.xml")
            .Should().ContainSingle().Subject;
        File.ReadAllText(backup).Should().Be(content);
        warning.Should().Contain(FilePath).And.Contain(backup);
    }

    [TestMethod]
    public void UnreadableFilesOfTheSameMomentAreAllKept()
    {
        for (var i = 0; i < 3; i++)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, $"broken {i}");
            SettingsFile.Load<Settings>(FilePath, out _);
        }

        Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Select(File.ReadAllText)
            .Should().BeEquivalentTo("broken 0", "broken 1", "broken 2");
    }

    [TestMethod]
    public void FileThatCannotBeMovedIsReportedAndDoesNotPreventTheStart()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

        using (new FileStream(FilePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            SettingsFile.Load<Settings>(FilePath, out var warning).Name.Should().Be("default");
            warning.Should().Contain("could not be preserved");
        }
    }
}
