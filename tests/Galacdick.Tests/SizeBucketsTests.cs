using Galacdick.Messaging;

namespace Galacdick.Tests;

/// <summary>Границы размерных бакетов юмора — таблица phrases-algorithm.md §2 (границы включаются вверх).</summary>
public class SizeBucketsTests
{
    [Theory]
    [InlineData(-2.0, SizeBucket.Human)]
    [InlineData(0.49, SizeBucket.Human)]
    [InlineData(0.5, SizeBucket.City)]
    [InlineData(3.99, SizeBucket.City)]
    [InlineData(4.0, SizeBucket.Planet)]
    [InlineData(7.99, SizeBucket.Planet)]
    [InlineData(8.0, SizeBucket.Space)]
    [InlineData(12.99, SizeBucket.Space)]
    [InlineData(13.0, SizeBucket.Stellar)]
    [InlineData(17.99, SizeBucket.Stellar)]
    [InlineData(18.0, SizeBucket.Galactic)]
    [InlineData(22.99, SizeBucket.Galactic)]
    [InlineData(23.0, SizeBucket.Universal)]
    [InlineData(27.99, SizeBucket.Universal)]
    [InlineData(28.0, SizeBucket.Omega)]
    [InlineData(35.0, SizeBucket.Omega)]
    public void Of_MapsLog10LengthToBucket(double x, SizeBucket expected) =>
        Assert.Equal(expected, SizeBuckets.Of(x));
}
