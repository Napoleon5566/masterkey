using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

public class RateLimiterTests
{
    [Fact]
    public void HundredCallsInOneSecondGiveOneLineThenTheCount()
    {
        var now = 0.0;
        var limiter = new RateLimiter(() => now);
        var lines = new List<string>();
        for (var i = 0; i < 100; i++)
        {
            now = i / 100.0;
            var line = limiter.Line("MK-C020", "boom");
            if (line != null) lines.Add(line);
        }
        Assert.Equal(new[] { "MK-C020 boom" }, lines);

        now = 10.1;
        Assert.Equal("MK-C020 boom (suppressed 99)", limiter.Line("MK-C020", "boom"));
        now = 10.2;
        Assert.Null(limiter.Line("MK-C020", "boom"));
    }

    [Fact]
    public void CodesAreLimitedSeparately()
    {
        var now = 0.0;
        var limiter = new RateLimiter(() => now);
        Assert.NotNull(limiter.Line("MK-C020", "a"));
        Assert.NotNull(limiter.Line("MK-C030", "b"));
        Assert.Null(limiter.Line("MK-C020", "a"));
    }

    [Fact]
    public void NoSuppressedSuffixWhenNothingWasSuppressed()
    {
        var now = 0.0;
        var limiter = new RateLimiter(() => now);
        limiter.Line("MK-C020", "a");
        now = 11;
        Assert.Equal("MK-C020 a", limiter.Line("MK-C020", "a"));
    }
}
