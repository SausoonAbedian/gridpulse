using GridPulse.ServiceDefaults;

namespace GridPulse.Ingestion.Api.Tests;

public class CorrelationTests
{
    [Theory]
    [InlineData("abc-123")]
    [InlineData("order_42.retry")]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    public void Safe_ids_are_kept(string id)
    {
        Assert.Equal(id, Correlation.Sanitize(id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("line\nbreak")]
    [InlineData("{json}")]
    [InlineData("ünïcode")]
    public void Unsafe_ids_are_dropped(string? id)
    {
        Assert.Null(Correlation.Sanitize(id));
    }

    [Fact]
    public void Ids_longer_than_the_limit_are_dropped()
    {
        Assert.NotNull(Correlation.Sanitize(new string('a', Correlation.MaxLength)));
        Assert.Null(Correlation.Sanitize(new string('a', Correlation.MaxLength + 1)));
    }
}
