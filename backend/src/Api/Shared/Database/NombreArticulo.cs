namespace Api.Shared.Database;

/// <summary>
/// Cómo se nombra un producto en pantallas, avisos, auditoría y exportaciones: nombre, talle y color, y el código de barras
/// más chico si tiene. El código de Dux (SKU) no se muestra: sólo sirve para emparejar, y se puede seguir buscando por él.
/// </summary>
public static class NombreArticulo
{
    /// <summary>El código de barras más chico (el más corto; entre iguales, el primero en orden), o null si no tiene.</summary>
    public static string? BarrasMasChico(IEnumerable<string>? barras) =>
        (barras ?? []).Select(b => b.Trim()).Where(b => b.Length > 0)
            .OrderBy(b => b.Length).ThenBy(b => b, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>«Paleta Serie Blue 41.5 Blanco · 7790001».</summary>
    public static string Visible(string? nombre, string? talle, string? color, IEnumerable<string>? barras)
    {
        var partes = new[] { string.IsNullOrWhiteSpace(nombre) ? "Producto sin nombre" : nombre.Trim(), talle, color }
            .Where(x => !string.IsNullOrWhiteSpace(x));
        var texto = string.Join(' ', partes);
        return BarrasMasChico(barras) is { } b ? $"{texto} · {b}" : texto;
    }

    public static string Visible(this Articulo a) => Visible(a.Nombre, a.Talle, a.Color, a.CodigosBarra);
}
