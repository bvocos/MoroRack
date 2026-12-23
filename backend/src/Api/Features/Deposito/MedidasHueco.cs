namespace Api.Features.Deposito;

// Centímetros útiles. Las medidas explícitas se reservan antes de repartir el resto.
internal record MedidasHueco(double Ancho, double Alto, double Fondo)
{
    public static IEnumerable<(int Nivel, int Posicion, bool B, MedidasHueco Medidas)> De(DatosEstanteria e)
    {
        var d = e.Distribucion;
        if (d?.Nichos is { } nichos)
        {
            foreach (var n in nichos)
                yield return (n.Nivel, n.Posicion, false, new(n.Ancho, n.Alto, e.Profundidad * 100));
            yield break;
        }
        var tramos = d?.Tramos;
        var libres = tramos?.Count(t => t.LargoM is null) ?? 1;
        var resto = e.Ancho - (tramos?.Sum(t => t.LargoM ?? 0) ?? 0);
        var fondos = e.Mueble?.Acceso?.Fondos.ToDictionary(f => (f.Nivel, f.Posicion));
        for (int i = 0; i < (tramos?.Count ?? 1); i++)
        {
            var t = tramos?[i];
            var ancho = (t?.LargoM ?? resto / libres) * 100;
            var niveles = t?.Niveles ?? e.Niveles;
            var ajustes = (t?.Ajustes ?? d?.Ajustes ?? []).ToDictionary(a => (a.Nivel, a.Posicion));
            var filas = new List<(double? Alto, double?[] Altos, double[] Anchos)>();
            for (int n = 1; n <= niveles; n++)
            {
                int cantidad = t?.Cantidad(n, e.PosicionesPorNivel) ?? e.PosicionesPorNivel;
                var fila = ajustes.GetValueOrDefault((n, 0));
                var util = fila?.AnchoUtilCm ?? e.AnchoUtilCm ?? ancho;
                if (util > ancho + 1e-8 || d?.LargoEspacioM * cantidad * 100 > ancho + 1e-8) yield break;
                double? paso = d?.LargoEspacioM is double m ? Math.Min(m * 100, util / cantidad) : null;
                var celdas = Enumerable.Range(1, cantidad).Select(j => ajustes.GetValueOrDefault((n, j))).ToArray();
                var anchos = Repartir(util, celdas.Select(a => a?.AnchoUtilCm ?? paso).ToArray());
                if (anchos is null) yield break;
                var alturas = celdas.Select(a => a?.AlturaUtilCm).ToArray();
                var mayor = alturas.Max() ?? 0;
                double? alto = fila?.AlturaUtilCm ?? e.AlturaUtilCm;
                if (alto == null && (alturas.All(a => a.HasValue) || mayor > e.Alto * 100 / niveles)) alto = mayor;
                filas.Add((alto, alturas, anchos));
            }
            var altos = Repartir(e.Alto * 100, filas.Select(f => f.Alto).ToArray());
            if (altos is null) yield break;
            for (int n = 0; n < filas.Count; n++)
            {
                var fila = filas[n];
                for (int j = 0; j < fila.Anchos.Length; j++)
                {
                    var alto = fila.Altos[j] ?? altos[n];
                    if (alto > altos[n] + 1e-8) continue;
                    int pos = i * 100 + j + 1;
                    var f = fondos?.GetValueOrDefault((n + 1, pos));
                    var fondo = f is null ? e.Profundidad * 100 : f.FrenteCm > 0 ? f.FrenteCm : f.ReversoCm;
                    yield return (n + 1, pos, false, new(fila.Anchos[j], alto, fondo));
                    if (f?.Separado() == true) yield return (n + 1, pos, true, new(fila.Anchos[j], alto, f.ReversoCm));
                }
            }
        }
    }

    private static double[]? Repartir(double total, double?[] valores)
    {
        var resto = total - (valores.Sum() ?? 0);
        int libres = valores.Count(v => v is null);
        if (resto < -1e-8 || libres > 0 && resto <= 0) return null;
        return valores.Select(v => v ?? resto / libres).ToArray();
    }
}
