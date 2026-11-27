using WpfApp4.Emu.Machines.C64;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64MouseDeltaMapperTests
{
    [Fact]
    public void Map_ShouldDivideByTheScaleSeparatelyForEachAxis()
    {
        var mapper = new C64MouseDeltaMapper();

        Assert.Equal((10, 5), mapper.Map(30, 20, dipPerPixelX: 3, dipPerPixelY: 4));
    }

    [Fact]
    public void Map_ShouldCarryTheFractionalRemainderToTheNextMove()
    {
        var mapper = new C64MouseDeltaMapper();

        // 0,4 px na ruch: pierwsze dwa ruchy dają 0, trzeci przekracza 1 px
        Assert.Equal((0, 0), mapper.Add(0.4, -0.4));
        Assert.Equal((0, 0), mapper.Add(0.4, -0.4));
        Assert.Equal((1, -1), mapper.Add(0.4, -0.4));
        Assert.Equal((0, 0), mapper.Add(0.1, -0.1)); // zostało 0,2 + 0,1
    }

    [Fact]
    public void Map_ShouldNotLoseOrInventDistanceOverManySmallMoves()
    {
        var mapper = new C64MouseDeltaMapper();
        int totalX = 0, totalY = 0;

        for (var i = 0; i < 1000; i++)
        {
            var (x, y) = mapper.Map(1, -1, 2.31, 2.89);
            totalX += x;
            totalY += y;
        }

        Assert.InRange(totalX, (int)(1000 / 2.31) - 1, (int)(1000 / 2.31) + 1);
        Assert.InRange(-totalY, (int)(1000 / 2.89) - 1, (int)(1000 / 2.89) + 1);
    }

    [Fact]
    public void Reset_ShouldDropTheRemainder()
    {
        var mapper = new C64MouseDeltaMapper();
        mapper.Add(0.9, 0.9);

        mapper.Reset();

        Assert.Equal((0, 0), mapper.Add(0.2, 0.2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Map_ShouldRejectNonPositiveScale(double scale) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new C64MouseDeltaMapper().Map(1, 1, scale, 1));
}
