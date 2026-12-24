using System.Text.RegularExpressions;
using Api.Shared.Database;

namespace Api.Features.Deposito;

/// <summary>Una ubicación que el plano pide que exista. La clave es lo que no cambia aunque cambie el código.</summary>
public sealed record UbicacionDeseada(Guid? EstanteriaId, Guid? ZonaId, int? Nivel, int? Posicion, string Codigo, bool CaraB = false)
{
    public (Guid?, Guid?, int?, int?, bool) Clave => (EstanteriaId, ZonaId, Nivel, Posicion, CaraB);
}

/// <summary>
/// Códigos de ubicación: <c>P02-E03-N02</c> (pasillo, estantería y nivel, el 1 es el de abajo) y, si el nivel tiene más
/// de una posición, <c>P02-E03-N02-C01</c>. Las zonas tienen el suyo.
/// </summary>
public static partial class CodigosUbicacion
{
    public const int MaximoPasillo = 99;
    public const int MaximoNumero = 99;
    public const int MaximoNiveles = 20;
    public const int MaximoPosiciones = 99;

    public static string DeEstanteria(int pasillo, int numero) => $"P{pasillo:00}-E{numero:00}";

    public static string DeEstante(int pasillo, int numero, int nivel, int posicion, int posicionesPorNivel) =>
        posicionesPorNivel > 1 ? $"{DeEstanteria(pasillo, numero)}-N{nivel:00}-C{posicion:00}" : $"{DeEstanteria(pasillo, numero)}-N{nivel:00}";

    /// <summary>Todas las de una estantería, de abajo hacia arriba y de izquierda a derecha.</summary>
    public static IEnumerable<UbicacionDeseada> DeEstanteria(Estanteria e)
    {
        var mueble = Mobiliario.Leer(e.ConfiguracionMueble);
        if (mueble?.Almacena == false) yield break;
        var separadas = mueble?.Acceso?.Fondos.Where(f => f.Separado()).Select(f => (f.Nivel, f.Posicion)).ToHashSet();
        var distribucion = DistribucionRack.Leer(e.DistribucionInterna);
        if (distribucion?.Nichos is { } nichos)
        {
            foreach (var n in nichos)
                yield return new(e.Id, null, n.Nivel, n.Posicion,
                    DeEstante(e.Pasillo, e.Numero, n.Nivel, n.Posicion, Math.Max(n.Posicion, e.PosicionesPorNivel)));
            yield break;
        }
        var tramos = distribucion?.Tramos;
        for (var i = 0; i < (tramos?.Count ?? 1); i++)
        for (var nivel = 1; nivel <= (tramos?[i].Niveles ?? e.Niveles); nivel++)
            for (var p = 1; p <= (tramos?[i].Cantidad(nivel, e.PosicionesPorNivel) ?? e.PosicionesPorNivel); p++)
            {
                // Bloques de 99 posiciones, sin cambiar la clave histórica del primer tramo.
                var posicion = i * 100 + p;
                var codigo = i == 0 ? DeEstante(e.Pasillo, e.Numero, nivel, p, Math.Max(p, e.PosicionesPorNivel))
                    : $"{DeEstanteria(e.Pasillo, e.Numero)}-T{i + 1:00}-N{nivel:00}-C{p:00}";
                yield return new UbicacionDeseada(e.Id, null, nivel, posicion, codigo);
                if (separadas?.Contains((nivel, posicion)) == true)
                    yield return new UbicacionDeseada(e.Id, null, nivel, posicion, codigo.Replace("-N", "-B"), true);
            }
    }

    public static UbicacionDeseada DeZona(Zona z) => new(null, z.Id, null, null, z.Codigo);

    /// <summary>
    /// El código de un sector nuevo, sacado de su nombre: «Calzado» → <c>SEC-CALZADO</c>. Sin acentos, hasta 12 letras del
    /// nombre y, si ya existe, <c>-2</c>, <c>-3</c>… Se puede cambiar en el editor, como el de una zona.
    /// </summary>
    public static string DeSector(string nombre, ISet<string> usados)
    {
        var sinAcentos = new string(nombre.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        var letras = NoAlfanumerico().Replace(sinAcentos.ToUpperInvariant(), "-").Trim('-');
        if (letras.Length > 12) letras = letras[..12].TrimEnd('-');
        var base_ = letras.Length > 0 ? $"SEC-{letras}" : "SECTOR";
        var codigo = base_;
        for (var n = 2; usados.Contains(codigo); n++) codigo = $"{base_}-{n}";
        return codigo;
    }

    [GeneratedRegex("[^A-Z0-9]+")]
    private static partial Regex NoAlfanumerico();

    /// <summary>Mayúsculas, números y guiones; empieza con letra o número. No puede parecerse a uno de estantería.</summary>
    public static string? ErrorCodigoZona(string codigo)
    {
        if (!CodigoZonaValido().IsMatch(codigo)) return $"El código «{codigo}» tiene que tener de 2 a 20 letras mayúsculas, números o guiones.";
        if (PareceDeEstanteria().IsMatch(codigo)) return $"El código «{codigo}» se confunde con el de una estantería.";
        return null;
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9-]{1,19}$")]
    private static partial Regex CodigoZonaValido();

    [GeneratedRegex(@"^P\d{2}-E\d{2}")]
    private static partial Regex PareceDeEstanteria();
}
