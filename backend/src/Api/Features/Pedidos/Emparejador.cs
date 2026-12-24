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

    /// <summary>Algunos colores que Tienda Nube escribe en inglés y Dux en español.</summary>
    private static readonly Dictionary<string, string> Colores = new()
    {
        ["blue"] = "azul", ["white"] = "blanco", ["red"] = "rojo", ["black"] = "negro", ["green"] = "verde", ["yellow"] = "amarillo",
        ["pink"] = "rosa", ["grey"] = "gris", ["gray"] = "gris", ["orange"] = "naranja", ["violet"] = "violeta", ["purple"] = "violeta",
        ["silver"] = "plateado", ["gold"] = "dorado", ["brown"] = "marron",
    };

    private static string Compacto(string t) => new(Normalizar(t).Where(char.IsLetterOrDigit).ToArray());

    /// <summary>
    /// Una sugerencia, nunca una elección: el candidato cuyo talle o color aparece en los valores o en el nombre de Tienda
    /// Nube («Series Blue» → Azul, «L/XL» = «L-XL»). Null si ninguno o si empatan. La confirma una persona.
    /// </summary>
    public static Guid? Sugerir(LineaLeida linea, IReadOnlyCollection<Articulo> candidatos)
    {
        var palabras = linea.Valores.SelectMany(v => v.Split(" / ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Concat(linea.Valores)
            .Concat(linea.Nombre.Split([' ', '(', ')', '-', '|'], StringSplitOptions.RemoveEmptyEntries).Select(p => p.TrimEnd(',')))
            .Select(Compacto).Where(p => p.Length > 0).ToHashSet();
        foreach (var p in palabras.ToList()) if (Colores.TryGetValue(p, out var es)) palabras.Add(es);
        bool Tiene(string? atributo) => atributo is not null && Compacto(atributo) is { Length: > 0 } a && palabras.Contains(a);
        var puntajes = candidatos.Where(a => a.Activo).Select(a => (a.Id, Puntos: (Tiene(a.Talle) ? 1 : 0) + (Tiene(a.Color) ? 1 : 0)))
            .Where(x => x.Puntos > 0).OrderByDescending(x => x.Puntos).ToList();
        return puntajes.Count > 0 && (puntajes.Count == 1 || puntajes[0].Puntos > puntajes[1].Puntos) ? puntajes[0].Id : null;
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
