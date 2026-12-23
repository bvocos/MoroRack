using System.Text.Json;

namespace Api.Features.Deposito;

// Posición cero representa el nivel completo. Conservamos las excepciones
// temporalmente fuera del rack para poder volver a ampliar la distribución.
public sealed record AjusteRack(int Nivel, int Posicion, double? AnchoUtilCm, double? AlturaUtilCm);

public sealed record TramoRack(double? LargoM, int? Niveles, Dictionary<int, int>? Divisiones, List<AjusteRack>? Ajustes)
{
    public int Cantidad(int nivel, int heredada) => Divisiones?.GetValueOrDefault(nivel, heredada) ?? heredada;
}

public sealed record Nicho(int Nivel, int Posicion, double X, double Z, double Ancho, double Alto);

public sealed record DistribucionRack(double? LargoEspacioM, List<AjusteRack>? Ajustes, List<TramoRack>? Tramos = null,
    List<Nicho>? Nichos = null, int UltimoNicho = 0)
{
    public static DistribucionRack? Leer(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<DistribucionRack>(json);

    public string Serializar() => JsonSerializer.Serialize(this);

    public static long Cantidad(DatosEstanteria e)
    {
        if (e.Distribucion?.Nichos is { } nichos) return nichos.Count;
        if (e.Distribucion?.Tramos is not { } lista) return (long)Math.Max(0, e.Niveles) * Math.Max(0, e.PosicionesPorNivel);
        if (lista.Count is < 1 or > 99) return int.MaxValue;
        long total = 0;
        foreach (var t in lista)
        {
            if (t is null || (t.Niveles ?? e.Niveles) is < 1 or > 20) return int.MaxValue;
            for (int n = 1; n <= (t.Niveles ?? e.Niveles); n++) total += t.Cantidad(n, e.PosicionesPorNivel);
        }
        return total;
    }

    public bool Compatible(DatosEstanteria e)
    {
        if (UltimoNicho is < 0 or > 7821) return false;
        if (Nichos != null) return Tramos == null && e.Mueble?.Tipo == TipoMueble.Modular && NichosValidos(e);
        if (Tramos is null) return true;
        if (e.Mueble is { Tipo: not TipoMueble.Rack } || Tramos.Count is < 1 or > 99 ||
            Tramos.Any(t => t is null || t.LargoM <= 0 || (t.Niveles ?? e.Niveles) is < 1 or > 20 ||
                t.Divisiones?.Any(p => p.Key is < 1 or > 20 || p.Value is < 1 or > 99) == true ||
                t.Ajustes != null && !new DistribucionRack(null, t.Ajustes).Valida())) return false;
        var resto = e.Ancho - Tramos.Sum(t => t.LargoM ?? 0);
        var libres = Tramos.Count(t => t.LargoM == null);
        if (resto < -1e-12 * e.Ancho || libres > 0 && resto <= 0) return false;
        foreach (var t in Tramos)
        {
            var largo = t.LargoM ?? resto / libres;
            var niveles = t.Niveles ?? e.Niveles;
            var ajustes = (t.Ajustes ?? Ajustes!).ToDictionary(a => (a.Nivel, a.Posicion));
            var alturas = new List<(double? Fija, double Mayor)>();
            for (var n = 1; n <= niveles; n++)
            {
                var cant = t.Cantidad(n, e.PosicionesPorNivel);
                if (cant is < 1 or > 99 || LargoEspacioM * cant > largo * (1 + 1e-12)) return false;
                var fila = ajustes.GetValueOrDefault((n, 0));
                var ancho = fila?.AnchoUtilCm ?? e.AnchoUtilCm ?? largo * 100;
                if (ancho > largo * 100 * (1 + 1e-12)) return false;
                var celdas = Enumerable.Range(1, cant).Select(i => ajustes.GetValueOrDefault((n, i))).ToArray();
                double? paso = LargoEspacioM is double m ? Math.Min(m * 100, ancho / cant) : null;
                var suma = celdas.Sum(c => c?.AnchoUtilCm ?? paso ?? 0);
                if (suma > ancho * (1 + 1e-12) || suma >= ancho && paso == null && celdas.Any(c => c?.AnchoUtilCm == null)) return false;
                var mayor = celdas.Max(c => c?.AlturaUtilCm ?? 0);
                double? altura = fila?.AlturaUtilCm ?? e.AlturaUtilCm;
                if (altura == null && (mayor > e.Alto * 100 / niveles || celdas.All(c => c?.AlturaUtilCm != null))) altura = mayor;
                alturas.Add((altura, mayor));
            }
            var disponible = e.Alto * 100 - alturas.Sum(a => a.Fija ?? 0);
            var auto = alturas.Count(a => a.Fija == null);
            if (disponible < -1e-10 * e.Alto || auto > 0 && disponible <= 0 ||
                alturas.Any(a => a.Mayor > (a.Fija ?? disponible / auto))) return false;
        }
        return true;
    }

    private bool NichosValidos(DatosEstanteria e)
    {
        const double eps = 1e-8;
        if (Nichos is not { Count: > 0 and <= 9801 }) return false;
        var claves = new HashSet<(int, int)>();
        foreach (var n in Nichos)
        {
            if (n is null || n.Nivel is < 1 or > 99 || n.Posicion is < 1 or > 99 ||
                !claves.Add((n.Nivel, n.Posicion)) || n.X < 0 || n.Z < 0 || n.Ancho <= 0 || n.Alto <= 0 ||
                !double.IsFinite(n.X + n.Z + n.Ancho + n.Alto) ||
                n.X + n.Ancho > e.Ancho * 100 + eps || n.Z + n.Alto > e.Alto * 100 + eps) return false;
            if (n.Nivel <= 20 ? n.Nivel > e.Niveles || n.Posicion > e.PosicionesPorNivel :
                (n.Nivel - 21) * 99 + n.Posicion > UltimoNicho) return false;
        }
        var activos = new List<Nicho>();
        foreach (var n in Nichos.OrderBy(n => n.X))
        {
            activos.RemoveAll(b => b.X + b.Ancho <= n.X + eps);
            if (activos.Any(b => n.Z + eps < b.Z + b.Alto && b.Z + eps < n.Z + n.Alto)) return false;
            activos.Add(n);
        }
        return true;
    }

    public bool Valida()
    {
        static bool Positiva(double? valor) => valor is null || (double.IsFinite(valor.Value) && valor > 0);
        if (!Positiva(LargoEspacioM) || Ajustes is null) return false;
        var claves = new HashSet<(int, int)>();
        foreach (var a in Ajustes)
            if (a is null || a.Nivel is < 1 or > CodigosUbicacion.MaximoNiveles ||
                a.Posicion is < 0 or > CodigosUbicacion.MaximoPosiciones ||
                !Positiva(a.AnchoUtilCm) || !Positiva(a.AlturaUtilCm) ||
                !claves.Add((a.Nivel, a.Posicion))) return false;
        return true;
    }
}
