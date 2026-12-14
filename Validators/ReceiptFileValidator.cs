using task2.Exceptions;

namespace task2.Validators;

public record ValidatedReceiptFile(string ContentType, string Extension, string SafeFileName);

public static class ReceiptFileValidator
{
    public const int MaxFileNameLength = 100;
    private const int HeaderLength = 12;

    private static readonly char[] ExtraInvalidChars = { '<', '>', ':', '"', '|', '?', '*' };

    public static ValidatedReceiptFile Validate(Stream? content, long length, string? fileName, long maxBytes)
    {
        if (content is null || length <= 0)
            throw new BadRequestException("Файл порожній або відсутній.");

        if (length > maxBytes)
            throw new BadRequestException($"Розмір файлу перевищує {maxBytes / 1024 / 1024} МБ.");

        var header = new byte[HeaderLength];
        var read = ReadHeader(content, header);

        content.Seek(0, SeekOrigin.Begin);

        var detected = Detect(header.AsSpan(0, read));
        if (detected is null)
            throw new BadRequestException("Дозволені лише справжні JPEG, PNG і WebP.");

        var (contentType, extension) = detected.Value;
        return new ValidatedReceiptFile(contentType, extension, SanitizeFileName(fileName, extension));
    }

    private static int ReadHeader(Stream content, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = content.Read(buffer, total, buffer.Length - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
    private static (string ContentType, string Extension)? Detect(ReadOnlySpan<byte> h)
    {
        // JPEG: FF D8 FF
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF)
            return ("image/jpeg", "jpg");

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (h.Length >= 8 && h[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return ("image/png", "png");

        // WebP: "RIFF" + 4 байти розміру + "WEBP"
        if (h.Length >= 12
            && h[..4].SequenceEqual("RIFF"u8)
            && h[8..12].SequenceEqual("WEBP"u8))
            return ("image/webp", "webp");

        return null;
    }

    public static string SanitizeFileName(string? fileName, string fallbackExtension)
    {
        var name = (fileName ?? "").Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];

        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name
            .Where(c => !char.IsControl(c) && !invalid.Contains(c) && !ExtraInvalidChars.Contains(c))
            .ToArray())
            .Trim()
            .Trim('.');

        if (cleaned.Length > MaxFileNameLength)
        {
            var ext = Path.GetExtension(cleaned);
            if (ext.Length > 10) ext = "";
            cleaned = cleaned[..(MaxFileNameLength - ext.Length)] + ext;
        }

        return cleaned.Length == 0 ? "receipt." + fallbackExtension : cleaned;
    }
}