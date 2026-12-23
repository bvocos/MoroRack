using System.Text.RegularExpressions;
using Api.Shared.Database;

namespace Api.Features.Deposito;

/// <summary>Una ubicación que el plano pide que exista. La clave es lo que no cambia aunque cambie el código.</summary>
public sealed record UbicacionDeseada(Guid? EstanteriaId, Guid? ZonaId, int? Nivel, int? Posicion, string Codigo)
{
    public (Guid?, Guid?, int?, int?) Clave => (EstanteriaId, ZonaId, Nivel, Posicion);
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
        if (Mobiliario.Leer(e.ConfiguracionMueble)?.Almacena == false) yield break;
        for (var nivel = 1; nivel <= e.Niveles; nivel++)
            for (var posicion = 1; posicion <= e.PosicionesPorNivel; posicion++)
                yield return new UbicacionDeseada(e.Id, null, nivel, posicion, DeEstante(e.Pasillo, e.Numero, nivel, posicion, e.PosicionesPorNivel));
    }

    public static UbicacionDeseada DeZona(Zona z) => new(null, z.Id, null, null, z.Codigo);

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
