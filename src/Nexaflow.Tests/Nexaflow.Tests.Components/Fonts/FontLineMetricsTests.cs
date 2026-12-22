using System;
using System.Buffers.Binary;
using Nexaflow.Fonts;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Fonts;

/// <summary>How far a face's lines reach, as its own tables say it.</summary>
[TestClass]
[CoversNode("fonts-library")]
public class FontLineMetricsTests
{
    private static byte[] Table(int length, params (int At, int Value)[] fields)
    {
        var table = new byte[length];
        foreach (var (at, value) in fields) BinaryPrimitives.WriteInt16BigEndian(table.AsSpan(at), (short)value);
        return table;
    }

    private static readonly byte[] Head = Table(54, (18, 1000));
    private static readonly byte[] Hhea = Table(36, (4, 900), (6, -200), (8, 150));

    private static byte[] Os2(int selection) => Table(96, (62, selection), (68, 750), (70, -250), (72, 90), (74, 950), (76, 210));

    [TestMethod]
    public void AFace_IsMeasuredByItsWindowsReach_WithWhateverTheHeadersOwnGoesPastIt() =>
        Assert.AreEqual(new FontLineMetrics(0.95, 0.21, 0.09), FontLineMetrics.Read(Head, Hhea, Os2(0)));

    [TestMethod]
    public void AFaceAskingForItsTypographicMetrics_IsMeasuredByThem() =>
        Assert.AreEqual(new FontLineMetrics(0.75, 0.25, 0.09), FontLineMetrics.Read(Head, Hhea, Os2(1 << 7)));

    [TestMethod]
    public void AFaceWithNoWindowsTable_IsMeasuredByItsHeader() =>
        Assert.AreEqual(new FontLineMetrics(0.9, 0.2, 0.15), FontLineMetrics.Read(Head, Hhea, default));

    [TestMethod]
    public void AFaceSayingNothing_IsNotMeasured() => Assert.IsNull(FontLineMetrics.Read(default, Hhea, Os2(0)));
}
