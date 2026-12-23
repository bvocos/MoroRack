using System.Text.Json;

namespace Api.Features.Deposito;

// Posición cero representa el nivel completo. Conservamos las excepciones
// temporalmente fuera del rack para poder volver a ampliar la distribución.
public sealed record AjusteRack(int Nivel, int Posicion, double? AnchoUtilCm, double? AlturaUtilCm);

public sealed record DistribucionRack(double? LargoEspacioM, List<AjusteRack>? Ajustes)
{
    public static DistribucionRack? Leer(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<DistribucionRack>(json);

    public string Serializar() => JsonSerializer.Serialize(this);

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
