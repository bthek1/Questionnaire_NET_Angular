using FormBuilder.Mobile.Core;

namespace FormBuilder.Mobile.Tests;

public class ServerAddressTests
{
    [Theory]
    [InlineData("https://forms.example.com/some/path?x=1", "https://forms.example.com")]
    [InlineData("  http://10.0.2.2:4200/ ", "http://10.0.2.2:4200")]
    public void Keeps_only_the_origin(string text, string origin) =>
        Assert.Equal(origin, ServerAddress.Parse(text, allowPlainHttp: true).ToString());

    [Fact]
    public void Refuses_plain_http_in_a_release_build()
    {
        var e = Assert.Throws<FormatException>(() => ServerAddress.Parse("http://example.com", allowPlainHttp: false));
        Assert.Equal("Only https:// addresses are allowed in this build.", e.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("example.com")]
    [InlineData("ftp://example.com")]
    public void Refuses_what_is_not_a_web_address(string text) =>
        Assert.Throws<FormatException>(() => ServerAddress.Parse(text, allowPlainHttp: true));
}
