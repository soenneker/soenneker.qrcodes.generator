using System;
using Soenneker.QrCodes.Generator.Abstract;
using Soenneker.QrCodes.Generator.Internal;

namespace Soenneker.QrCodes.Generator;

public sealed class QrCodeGenerator : IQrCodeGenerator
{
    private static readonly QrCodeOptions Defaults = new();

    public byte[] GeneratePng(string text, QrCodeOptions? options = null)
    {
        options ??= Defaults;
        return QrImageWriter.Png(QrEncoder.Encode(text, options), options);
    }

    public string GenerateSvg(string text, QrCodeOptions? options = null)
    {
        options ??= Defaults;
        return QrImageWriter.Svg(QrEncoder.Encode(text, options), options);
    }

    public string GeneratePngBase64(string text, QrCodeOptions? options = null) =>
        Convert.ToBase64String(GeneratePng(text, options));

    public string GeneratePngDataUri(string text, QrCodeOptions? options = null)
    {
        const string prefix = "data:image/png;base64,";
        byte[] png = GeneratePng(text, options);
        int encodedLength = ((png.Length + 2) / 3) * 4;
        return string.Create(prefix.Length + encodedLength, png, static (destination, bytes) =>
        {
            prefix.CopyTo(destination);
            if (!Convert.TryToBase64Chars(bytes, destination[prefix.Length..], out _))
                throw new InvalidOperationException("Unexpected Base64 length.");
        });
    }
}
