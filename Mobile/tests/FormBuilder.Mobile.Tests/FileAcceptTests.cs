using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Tests;

public class FileAcceptTests
{
    private static string? TypeOf(string extension) => extension switch
    {
        "pdf" => "application/pdf",
        "jpg" or "jpeg" => "image/jpeg",
        "png" => "image/png",
        _ => null,
    };

    [Theory]
    [InlineData(".pdf,.jpg,.jpeg,.png", "application/pdf image/jpeg image/png")]
    [InlineData(" .PDF , image/* ", "application/pdf image/*")]
    // An extension the phone does not know must not hide the files it names.
    [InlineData(".pdf,.sketch", "*/*")]
    [InlineData("pdf", "*/*")]
    [InlineData("", "*/*")]
    public void Turns_the_accept_attribute_into_mime_types(string accept, string expected) =>
        Assert.Equal(expected.Split(' '), FileAccept.MimeTypes([accept], TypeOf));

    [Fact]
    public void Takes_a_list_and_no_list()
    {
        Assert.Equal(["application/pdf", "image/png"], FileAccept.MimeTypes([".pdf", ".png", ".pdf"], TypeOf));
        Assert.Equal(["*/*"], FileAccept.MimeTypes(null, TypeOf));
    }
}
