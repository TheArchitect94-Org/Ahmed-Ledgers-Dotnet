using Accounting.Support;

namespace Accounting.Tests.Unit;

/// <summary>The float to string rule that the ledger hash and labels use. Expected text is PHP 8.4's output for the same float.</summary>
public class PhpFormatTests
{
    [Theory]
    [InlineData(100.0, "100")]
    [InlineData(12.5, "12.5")]
    [InlineData(0.1, "0.1")]
    [InlineData(-12.5, "-12.5")]
    [InlineData(0.30000000000000004, "0.3")]
    [InlineData(0.3333333333333333, "0.33333333333333")]
    [InlineData(1234.5678, "1234.5678")]
    [InlineData(123456789.1234, "123456789.1234")]
    [InlineData(999999999.9999, "999999999.9999")]
    [InlineData(10000000000000.0, "10000000000000")]
    [InlineData(100000000000000.0, "1.0E+14")]
    [InlineData(1e25, "1.0E+25")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1.0E-5")]
    [InlineData(2.5e-5, "2.5E-5")]
    public void FloatMatchesPhpStringConversion(double value, string expected)
    {
        Assert.Equal(expected, PhpFormat.Float(value));
    }

    [Fact]
    public void DecimalConvertsToTheNearestDouble()
    {
        Assert.Equal("12.5", PhpFormat.Float(PhpFormat.ToDouble(12.5000m)));
        Assert.Equal("100", PhpFormat.Float(PhpFormat.ToDouble(100.0000m)));
        Assert.Equal("0.33333333333333", PhpFormat.Float(PhpFormat.ToDouble(1m / 3m)));
    }
}
