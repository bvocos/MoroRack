namespace Api.Features.Deposito;

public sealed record FondoRack(int Nivel, int Posicion, double FrenteCm, double ReversoCm)
{
    public bool Separado() => FrenteCm > 0 && ReversoCm > 0;
}

// Sin acceso configurado el rack es simple. Sin asignación el espacio se comparte entero.
public sealed record AccesoRack(int PasilloB, List<FondoRack> Fondos)
{
    public bool Valido(DatosEstanteria e)
    {
        if (PasilloB is < 1 or > CodigosUbicacion.MaximoPasillo || Fondos is null ||
            Fondos.Count > DistribucionRack.Cantidad(e)) return false;
        var claves = new HashSet<(int, int)>();
        foreach (var f in Fondos)
        {
            if (f is null || f.Posicion < 1) return false;
            var tramo = e.Distribucion?.Tramos?.ElementAtOrDefault(f.Posicion / 100);
            if (tramo == null && f.Posicion >= 100 || f.Nivel < 1 || f.Nivel > (tramo?.Niveles ?? e.Niveles) ||
                f.Posicion % 100 == 0 || f.Posicion % 100 > (tramo?.Cantidad(f.Nivel, e.PosicionesPorNivel) ?? e.PosicionesPorNivel) || !claves.Add((f.Nivel, f.Posicion))) return false;
            var suma = f.FrenteCm + f.ReversoCm;
            if (!double.IsFinite(suma) || suma <= 0 || f.FrenteCm < 0 || f.ReversoCm < 0 ||
                suma > e.Profundidad * 100 * (1 + 1e-12)) return false;
        }
        return true;
    }

    public string Cara(int? nivel, int? posicion, bool caraB)
    {
        var f = Fondos.FirstOrDefault(f => f.Nivel == nivel && f.Posicion == posicion);
        return f is null ? "AB" : caraB || f.FrenteCm == 0 ? "B" : "A";
    }
}
