using System.Buffers.Binary;

namespace Api.Features.Deposito;

/// <param name="Orientacion">La orientación EXIF de un JPG (1 = derecha); null si no trae. El navegador la aplica al mostrarla.</param>
public sealed record ImagenDetectada(string Tipo, int AnchoPx, int AltoPx, int? Orientacion = null);

/// <summary>
/// Reconoce PNG, JPG y WebP por su contenido (la extensión y el tipo que manda el navegador no cuentan) y lee sus
/// medidas. Cualquier otra cosa, SVG incluido, no pasa: un SVG puede llevar código.
/// </summary>
public static class FormatoImagen
{
    public const int MaximoBytes = 10 * 1024 * 1024;
    public const int MaximoLado = 20_000;

    public static ImagenDetectada? Detectar(ReadOnlySpan<byte> d)
    {
        var imagen = Png(d) ?? Jpeg(d) ?? WebP(d);
        return imagen is { AnchoPx: > 0 and <= MaximoLado, AltoPx: > 0 and <= MaximoLado } ? imagen : null;
    }

    private static ImagenDetectada? Png(ReadOnlySpan<byte> d)
    {
        ReadOnlySpan<byte> firma = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (d.Length < 24 || !d[..8].SequenceEqual(firma) || !d.Slice(12, 4).SequenceEqual("IHDR"u8)) return null;
        return new("image/png", (int)BinaryPrimitives.ReadUInt32BigEndian(d.Slice(16, 4)), (int)BinaryPrimitives.ReadUInt32BigEndian(d.Slice(20, 4)));
    }

    /// <summary>Recorre los segmentos hasta el que describe el cuadro (SOF), que trae alto y ancho.</summary>
    private static ImagenDetectada? Jpeg(ReadOnlySpan<byte> d)
    {
        if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8 || d[2] != 0xFF) return null;
        var i = 2;
        int? orientacion = null;
        while (i + 9 < d.Length)
        {
            if (d[i] != 0xFF) return null;
            var marca = d[i + 1];
            if (marca == 0xFF) { i++; continue; }
            if (marca is 0xD8 or 0x01 or >= 0xD0 and <= 0xD7) { i += 2; continue; }
            var largo = BinaryPrimitives.ReadUInt16BigEndian(d.Slice(i + 2, 2));
            if (largo < 2) return null;
            if (marca == 0xE1 && i + 2 + largo <= d.Length) orientacion ??= OrientacionExif(d.Slice(i + 4, largo - 2));
            if (marca is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return new("image/jpeg", BinaryPrimitives.ReadUInt16BigEndian(d.Slice(i + 7, 2)), BinaryPrimitives.ReadUInt16BigEndian(d.Slice(i + 5, 2)), orientacion);
            i += 2 + largo;
        }
        return null;
    }

    /// <summary>El dato 0x0112 (Orientation) del primer directorio de un bloque «Exif», en orden Intel o Motorola.</summary>
    private static int? OrientacionExif(ReadOnlySpan<byte> app1)
    {
        if (app1.Length < 14 || !app1[..6].SequenceEqual("Exif\0\0"u8)) return null;
        var tiff = app1[6..];
        var intel = tiff[0] == 'I' && tiff[1] == 'I';
        if (!intel && !(tiff[0] == 'M' && tiff[1] == 'M')) return null;
        var directorio = (int)(intel ? BinaryPrimitives.ReadUInt32LittleEndian(tiff.Slice(4, 4)) : BinaryPrimitives.ReadUInt32BigEndian(tiff.Slice(4, 4)));
        if (directorio < 8 || directorio + 2 > tiff.Length) return null;
        int entradas = U16(tiff, directorio, intel);
        for (var n = 0; n < entradas; n++)
        {
            var pos = directorio + 2 + n * 12;
            if (pos + 12 > tiff.Length) return null;
            if (U16(tiff, pos, intel) == 0x0112) return U16(tiff, pos + 8, intel);
        }
        return null;
    }

    private static ushort U16(ReadOnlySpan<byte> d, int pos, bool intel) =>
        intel ? BinaryPrimitives.ReadUInt16LittleEndian(d.Slice(pos, 2)) : BinaryPrimitives.ReadUInt16BigEndian(d.Slice(pos, 2));

    private static ImagenDetectada? WebP(ReadOnlySpan<byte> d)
    {
        if (d.Length < 30 || !d[..4].SequenceEqual("RIFF"u8) || !d.Slice(8, 4).SequenceEqual("WEBP"u8)) return null;
        var bloque = d.Slice(12, 4);
        if (bloque.SequenceEqual("VP8 "u8))
        {
            if (d[23] != 0x9D || d[24] != 0x01 || d[25] != 0x2A) return null;
            return new("image/webp", BinaryPrimitives.ReadUInt16LittleEndian(d.Slice(26, 2)) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(d.Slice(28, 2)) & 0x3FFF);
        }
        if (bloque.SequenceEqual("VP8L"u8))
        {
            if (d[20] != 0x2F) return null;
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(d.Slice(21, 4));
            return new("image/webp", (int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }
        if (bloque.SequenceEqual("VP8X"u8))
            return new("image/webp", (d[24] | d[25] << 8 | d[26] << 16) + 1, (d[27] | d[28] << 8 | d[29] << 16) + 1);
        return null;
    }
}
