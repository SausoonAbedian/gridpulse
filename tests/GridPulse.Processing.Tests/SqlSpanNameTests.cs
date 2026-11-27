using GridPulse.Processing.Storage;

namespace GridPulse.Processing.Tests;

public class SqlSpanNameTests
{
    [Theory]
    [InlineData("INSERT INTO readings (meter_id) SELECT 1", "INSERT readings")]
    [InlineData("\n    insert into reading_aggregates_1m AS a (x) VALUES (1)", "INSERT reading_aggregates_1m")]
    [InlineData("DELETE FROM readings WHERE ts < now()", "DELETE readings")]
    [InlineData("UPDATE meters SET x = 1", "UPDATE meters")]
    [InlineData("SELECT count(*) FROM readings", "SELECT")]
    [InlineData("BEGIN", "BEGIN")]
    [InlineData("", "postgresql")]
    [InlineData(null, "postgresql")]
    public void Names_spans_after_the_statement(string? sql, string expected)
    {
        Assert.Equal(expected, SqlSpanName.From(sql));
    }
}
