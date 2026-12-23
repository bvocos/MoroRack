namespace Api.Features.Deposito;

public sealed record AccesorioMesa(string Tipo, string Apoyo, double X, double Y, double Ancho,
    double Profundidad, double Alto, double Rotacion);

internal static class Estaciones
{
    // Coordenadas locales en metros desde el centro del tablero.
    internal static bool Valida(DatosEstanteria e, Mobiliario m)
    {
        if (m.Estacion == Guid.Empty) return false;
        if (m.Tipo != TipoMueble.Mesa)
            return m.Superficie is null && m.EstanteSuperior is null && m.Accesorios is null;
        if (m.Superficie is not (null or "Lisa" or "Tapizada" or "Madera")) return false;
        if (m.Accesorios is not { } lista) return true;
        if (lista.Count > 64) return false;
        var t = Math.Min(.04, Math.Min(e.Alto, Math.Min(e.Ancho, e.Profundidad)) / 12);
        var previos = new List<(string Apoyo, DatosEstanteria Huella)>();
        foreach (var a in lista)
        {
            if (a is null || a.Tipo is not ("Computadora" or "Monitor" or "Impresora" or "Lector" or "Caja" or "Embalaje")
                || a.Apoyo is not ("Tablero" or "Inferior" or "Superior")
                || a.Ancho <= 0 || a.Profundidad <= 0 || a.Alto <= 0
                || !double.IsFinite(a.Ancho + a.Profundidad + a.Alto + a.X + a.Y + a.Rotacion)
                || Math.Abs(a.Rotacion) > 360) return false;
            var inferior = a.Apoyo == "Inferior";
            var superior = a.Apoyo == "Superior";
            if (inferior && (m.EstanteInferior != true || a.Alto > .81 * e.Alto - 2.5 * t + 1e-9)
                || superior && m.EstanteSuperior != true) return false;
            var r = a.Rotacion * Math.PI / 180;
            var c = Math.Abs(Math.Cos(r));
            var s = Math.Abs(Math.Sin(r));
            var dx = (c * a.Ancho + s * a.Profundidad) / 2;
            var dy = (s * a.Ancho + c * a.Profundidad) / 2;
            var margen = inferior || (!superior && m.EstanteSuperior == true) ? 1.5 * t : 0;
            if (Math.Abs(a.X) + dx > e.Ancho / 2 - margen + 1e-9 ||
                Math.Abs(a.Y + (superior ? e.Profundidad / 4 : 0)) + dy > e.Profundidad / (superior ? 4 : 2) - (inferior ? t / 2 : 0) + 1e-9 ||
                (!inferior && !superior && m.EstanteSuperior == true && a.Y - dy < -1e-9 && a.Alto > .6 - t + 1e-9))
                return false;
            var huella = e with { X = a.X, Y = a.Y, Ancho = a.Ancho, Profundidad = a.Profundidad, Rotacion = a.Rotacion };
            if (previos.Any(p => p.Apoyo == a.Apoyo && ColisionesMuebles.SePisan(p.Huella, huella))) return false;
            previos.Add((a.Apoyo, huella));
        }
        return true;
    }
}
