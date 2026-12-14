using System.Text;
using task2.Exceptions;
using task2.Validators;

namespace task2.Tests;

public class ReceiptFileValidatorTests
{
    private const long Max = 5 * 1024 * 1024;

    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 };
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };
    private static readonly byte[] WebP = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBP");

    [Theory]
    [InlineData("jpeg", "image/jpeg", "jpg")]
    [InlineData("png", "image/png", "png")]
    [InlineData("webp", "image/webp", "webp")]
    public void Validate_ShouldAcceptRealImages_AndRewindStream(string kind, string contentType, string extension)
    {
        var bytes = kind switch { "jpeg" => Jpeg, "png" => Png, _ => WebP };
        using var stream = new MemoryStream(bytes);

        // Ім'я навмисно «неправильне»: тип визначає лише вміст.
        var result = ReceiptFileValidator.Validate(stream, bytes.Length, "photo.bin", Max);

        Assert.Equal(contentType, result.ContentType);
        Assert.Equal(extension, result.Extension);
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public void Validate_ShouldRejectNullStream()
    {
        Assert.Throws<BadRequestException>(
            () => ReceiptFileValidator.Validate(null, 0, "a.jpg", Max));
    }

    [Fact]
    public void Validate_ShouldRejectEmptyFile()
    {
        using var stream = new MemoryStream();

        Assert.Throws<BadRequestException>(
            () => ReceiptFileValidator.Validate(stream, 0, "a.jpg", Max));
    }

    [Fact]
    public void Validate_ShouldRejectTooLargeFile()
    {
        using var stream = new MemoryStream(Jpeg);

        Assert.Throws<BadRequestException>(
            () => ReceiptFileValidator.Validate(stream, Max + 1, "a.jpg", Max));
    }

    [Fact]
    public void Validate_ShouldAcceptFileExactlyAtLimit()
    {
        using var stream = new MemoryStream(Jpeg);

        var result = ReceiptFileValidator.Validate(stream, Max, "a.jpg", Max);

        Assert.Equal("image/jpeg", result.ContentType);
    }

    [Fact]
    public void Validate_ShouldRejectTextRenamedToJpg()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("this is just a text file"));

        Assert.Throws<BadRequestException>(
            () => ReceiptFileValidator.Validate(stream, stream.Length, "receipt.jpg", Max));
    }

    [Fact]
    public void Validate_ShouldRejectExeRenamedToJpg()
    {
        var exe = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00 };
        using var stream = new MemoryStream(exe);

        Assert.Throws<BadRequestException>(
            () => ReceiptFileValidator.Validate(stream, stream.Length, "photo.jpg", Max));
    }

    [Fact]
    public void Validate_ShouldRejectTooShortFile()
    {
        using var stream = new MemoryStream(new byte[] { 0x89, 0x50, 0x4E });

        Assert.Throws<BadRequestException>(
            () => ReceiptFileValidator.Validate(stream, stream.Length, "a.png", Max));
    }

    [Fact]
    public void Validate_ShouldRejectRiffThatIsNotWebP()
    {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes("RIFF\0\0\0\0WAVE"));

        Assert.Throws<BadRequestException>(
            () => ReceiptFileValidator.Validate(stream, stream.Length, "a.webp", Max));
    }

    [Theory]
    [InlineData("../../etc/passwd.jpg", "passwd.jpg")]
    [InlineData("C:\\Users\\bob\\receipt.png", "receipt.png")]
    [InlineData("a<b>c?.jpg", "abc.jpg")]
    [InlineData("  ", "receipt.jpg")]
    [InlineData("..", "receipt.jpg")]
    [InlineData(null, "receipt.jpg")]
    public void SanitizeFileName_ShouldStripPathsAndInvalidChars(string? input, string expected)
    {
        Assert.Equal(expected, ReceiptFileValidator.SanitizeFileName(input, "jpg"));
    }

    [Fact]
    public void SanitizeFileName_ShouldLimitLength_AndKeepExtension()
    {
        var result = ReceiptFileValidator.SanitizeFileName(new string('a', 300) + ".jpg", "jpg");

        Assert.True(result.Length <= ReceiptFileValidator.MaxFileNameLength);
        Assert.EndsWith(".jpg", result);
    }
}