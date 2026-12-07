using Nexaflow.Features.Hdf5.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Hdf5;

/// <summary>
/// Letters typed into a dataset's grid find a row by its index, reckoned rather than read: the first index at or after where the
/// keyboard is whose digits begin with what was typed, going round past the last.
/// </summary>
[TestClass]
[CoversNode("hdf5-data-table")]
public sealed class Hdf5TableRowsTests
{
    [TestMethod]
    [DataRow("1", 0, 2000, 1)]
    [DataRow("1", 2, 2000, 10)]
    [DataRow("1", 20, 2000, 100)]
    [DataRow("1", 200, 2000, 1000)]
    [DataRow("1", 1500, 2000, 1500)]
    [DataRow("1", 2000, 2001, 1)]
    [DataRow("15", 16, 2000, 150)]
    [DataRow("15", 160, 2000, 1500)]
    [DataRow("199", 1999, 2000, 1999)]
    [DataRow("2", 1500, 2000, 2)]
    [DataRow("0", 50, 2000, 0)]
    [DataRow("05", 0, 2000, -1)]
    [DataRow("2001", 0, 2000, -1)]
    [DataRow("x", 0, 2000, -1)]
    [DataRow("2147483646", 0, int.MaxValue, 2147483646)]
    public void TypedDigits_FindTheNextIndexBeginningWithThem(string typed, int from, int count, int expected) =>
        Assert.AreEqual(expected, Hdf5TableRows.IndexBeginningWith(typed, from, count));
}
