using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class CsvFieldTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("hello", "hello")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("a\nb", "\"a\nb\"")]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("\tcmd", "'\tcmd")]
    [InlineData("=1,2", "\"'=1,2\"")]
    public void Escape_quotes_specials_and_prefixes_formula_leads(string? field, string expected)
    {
        Assert.Equal(expected, CsvField.Escape(field));
    }

    [Fact]
    public void Escape_prefixes_a_leading_carriage_return_and_quotes_the_field()
    {
        Assert.Equal("\"'\r=1\"", CsvField.Escape("\r=1"));
    }

    [Fact]
    public void Utf8Bom_starts_with_the_utf8_byte_order_mark()
    {
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, CsvField.Utf8Bom.GetPreamble());
    }
}
