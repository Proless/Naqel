namespace Naqel.Core.Tests.Transfers;

public sealed class ByteRangeTests
{
    [Theory]
    [InlineData(0L, 10L, 9L)]
    [InlineData(5L, 1L, 5L)]
    public void End_is_the_last_byte(long start, long length, long end)
    {
        Assert.Equal(end, new ByteRange(start, length).End);
    }

    [Fact]
    public void Rejects_invalid_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ByteRange(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ByteRange(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ByteRange.FromBounds(5, 4));
    }

    [Fact]
    public void Skip_returns_the_rest_of_the_range()
    {
        Assert.Equal(new ByteRange(13, 7), new ByteRange(10, 10).Skip(3));
        Assert.Equal(new ByteRange(20, 0), new ByteRange(10, 10).Skip(10));
        Assert.Equal(new ByteRange(3), ByteRange.All.Skip(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ByteRange(10, 10).Skip(11));
        Assert.Throws<ArgumentOutOfRangeException>(() => ByteRange.All.Skip(-1));
    }
}
