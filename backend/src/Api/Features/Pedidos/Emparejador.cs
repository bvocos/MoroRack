using System.Globalization;
using Api.Features.Pedidos.TiendaNube;
using Api.Features.Productos.Dux;
using Api.Shared.Database;

namespace Api.Features.Pedidos;

/// <summary>Qué artículo de Dux es un producto de Tienda Nube, y cómo se supo (o por qué no).</summary>
public sealed record Emparejamiento(EstadoLinea Estado, Guid? ArticuloId, ComoSeEmparejo? Como, string? Motivo);

/// <summary>
/// El SKU de Tienda Nube contra el código de Dux. Si varios artículos comparten el código (talles o colores), decide la
/// variante, con «41.5» = «41,5» y sin distinguir mayúsculas ni acentos. Si no alcanza, queda «sin emparejar» y elige una
/// persona; lo elegido se recuerda por el Id de la variante. Los kits los revisa siempre una persona.
/// </summary>
public static class Emparejador
{
    public static Emparejamiento Emparejar(LineaLeida linea, IReadOnlyCollection<Articulo> conEseCodigo, Guid? elegido)
    {
        if (elegido is { } e) return new(EstadoLinea.Emparejada, e, ComoSeEmparejo.Elegido, null);
        if (linea.Kit) return new(EstadoLinea.Kit, null, null, "Es un kit: revisalo a mano.");
        if (linea.Sku is null) return new(EstadoLinea.SinEmparejar, null, null, "No tiene SKU en Tienda Nube.");
        var activos = conEseCodigo.Where(a => a.Activo).ToList();
        if (activos.Count == 0)
            return new(EstadoLinea.SinEmparejar, null, null, conEseCodigo.Count > 0
                ? $"El código {linea.Sku} está deshabilitado en Dux."
                : $"No hay ningún artículo de Dux con el código {linea.Sku}.");
        if (activos.Count == 1) return new(EstadoLinea.Emparejada, activos[0].Id, ComoSeEmparejo.Codigo, null);

        var valores = linea.Valores.Select(Normalizar).Where(v => v.Length > 0).ToHashSet();
        bool Tiene(string? atributo) => atributo is not null && valores.Contains(Normalizar(atributo));
        // Primero, el que coincide en todo lo que tiene; si no, el único con ese talle, o el único con ese color.
        var elegidos = activos.Where(a => (a.Talle is null || Tiene(a.Talle)) && (a.Color is null || Tiene(a.Color)) && (a.Talle ?? a.Color) is not null).ToList();
        if (elegidos.Count != 1) elegidos = activos.Where(a => Tiene(a.Talle)).ToList() is { Count: 1 } t ? t : activos.Where(a => Tiene(a.Color)).ToList();
        if (elegidos.Count == 1) return new(EstadoLinea.Emparejada, elegidos[0].Id, ComoSeEmparejo.Variante, null);
        var cuales = valores.Count == 0 ? "y Tienda Nube no dice la variante" : $"y ninguno es justo «{string.Join(" / ", linea.Valores)}»";
        return new(EstadoLinea.SinEmparejar, null, null, $"Hay {activos.Count} artículos con el código {linea.Sku} {cuales}.");
    }

    /// <summary>Minúsculas, sin acentos ni «talle»/«color» adelante, y los números con punto y sin ceros de más: «Talle 41,50» = «41.5».</summary>
    public static string Normalizar(string texto)
    {
        var t = SincronizadorDux.Normalizar(texto).Trim();
        foreach (var prefijo in new[] { "talle ", "talla ", "color ", "numero ", "nro " })
            if (t.StartsWith(prefijo, StringComparison.Ordinal)) t = t[prefijo.Length..].Trim();
        var comoNumero = t.Replace(',', '.');
        return decimal.TryParse(comoNumero, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)
            ? n.ToString("0.###", CultureInfo.InvariantCulture)
            : string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
