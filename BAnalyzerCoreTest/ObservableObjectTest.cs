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

using BAnalyzer.Utils;
using System.Runtime.Serialization;
using System.Text;

namespace BAnalyzerCoreTest;

[TestClass]
public class ObservableObjectTest
{
    /// <summary>
    /// Settings as the applications store them.
    /// </summary>
    [DataContract(Namespace = "")]
    private sealed class Settings : ObservableObject
    {
        [DataMember]
        private int _range;

        /// <summary>
        /// A property that is stored.
        /// </summary>
        public int Range
        {
            get => _range;
            set => HasChanged = SetField(ref _range, value);
        }

        /// <summary>
        /// "True" if the last assignment has changed the value.
        /// </summary>
        public bool HasChanged { get; private set; }
    }

    [TestMethod]
    public void TellsWhichPropertyHasChanged()
    {
        // Arrange
        var settings = new Settings();
        var changes = new List<(object Sender, string Property, int Value)>();
        settings.PropertyChanged += (sender, e) => changes.Add((sender, e.PropertyName, settings.Range));

        // Act
        settings.Range = 75;

        // Assert: the new value is there already when the change is announced
        Assert.IsTrue(settings.HasChanged);
        CollectionAssert.AreEqual(new[] { ((object)settings, nameof(Settings.Range), 75) }, changes);
    }

    [TestMethod]
    public void SaysNothingIfTheValueStaysTheSame()
    {
        // Arrange
        var settings = new Settings { Range = 75 };
        var changeCount = 0;
        settings.PropertyChanged += (_, _) => changeCount++;

        // Act
        settings.Range = 75;

        // Assert
        Assert.IsFalse(settings.HasChanged);
        Assert.AreEqual(0, changeCount);
    }

    /// <summary>
    /// Settings that were stored before there was a common base class must still load and look the same afterwards.
    /// </summary>
    [TestMethod]
    public void LeavesNoTraceInWhatIsStored()
    {
        // Arrange
        const string stored =
            "<ObservableObjectTest.Settings xmlns:i=\"http://www.w3.org/2001/XMLSchema-instance\">" +
            "<_range>75</_range></ObservableObjectTest.Settings>";
        var serializer = new DataContractSerializer(typeof(Settings));

        // Act
        var settings = (Settings)serializer.ReadObject(new MemoryStream(Encoding.UTF8.GetBytes(stored)));
        using var result = new MemoryStream();
        serializer.WriteObject(result, settings);

        // Assert
        Assert.AreEqual(75, settings.Range);
        Assert.AreEqual(stored, Encoding.UTF8.GetString(result.ToArray()));
    }
}
