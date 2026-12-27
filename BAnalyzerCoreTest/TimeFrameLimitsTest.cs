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

namespace BAnalyzerCoreTest;

[TestClass]
public class TimeFrameLimitsTest
{
    private const double Newest = double.PositiveInfinity;

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FrameWithinTheDataStaysWhereItIs(bool endsWithNewest) =>
        Assert.AreEqual(150, TimeFrameLimits.LimitEnd(150, 20, 100, 200, endsWithNewest));

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FrameDoesNotBeginBeforeTheData(bool endsWithNewest) =>
        Assert.AreEqual(120, TimeFrameLimits.LimitEnd(90, 20, 100, 200, endsWithNewest));

    [TestMethod]
    public void FrameAtTheNewestDataFollowsNewData()
    {
        // Act: the first data, then three more updates
        var end = Newest;

        for (var dataEnd = 200; dataEnd < 204; dataEnd++)
        {
            end = TimeFrameLimits.LimitEnd(end, 20, 100, dataEnd, endsWithNewest: true);

            // Assert
            Assert.AreEqual(Newest, end);
        }
    }

    [TestMethod]
    public void FrameMovedByTheUserFollowsAgainOnlyAfterItHasReturnedToTheEnd()
    {
        // Act: moved back, then two updates
        var moved = TimeFrameLimits.LimitEnd(180, 20, 100, 200, endsWithNewest: true);
        moved = TimeFrameLimits.LimitEnd(moved, 20, 100, 201, endsWithNewest: true);
        moved = TimeFrameLimits.LimitEnd(moved, 20, 100, 202, endsWithNewest: true);
        var returned = TimeFrameLimits.LimitEnd(202.5, 20, 100, 202, endsWithNewest: true);

        // Assert
        Assert.AreEqual(180, moved);
        Assert.AreEqual(Newest, returned);
    }

    [TestMethod]
    public void FrameDoesNotRunAwayIfOnlyAPartOfTheHistoryIsLoaded()
    {
        // Act: the user has moved beyond the loaded part, which is then extended
        var end = TimeFrameLimits.LimitEnd(210, 20, 100, 200, endsWithNewest: false);
        var extended = TimeFrameLimits.LimitEnd(end, 20, 100, 205, endsWithNewest: false);

        // Assert
        Assert.AreEqual(200, end);
        Assert.AreEqual(200, extended);
    }

    [TestMethod]
    [DataRow(false, 110)]
    [DataRow(true, Newest)]
    public void DataShorterThanTheFrameIsShownAtItsEnd(bool endsWithNewest, double expected) =>
        Assert.AreEqual(expected, TimeFrameLimits.LimitEnd(105, 20, 100, 110, endsWithNewest));
}
