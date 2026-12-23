using Api.Shared.Database;

namespace Api.Features.Deposito;

internal static class ColisionesMuebles
{
    private const double Epsilon = 1e-9;

    private sealed class Huella(DatosEstanteria e, bool modificada)
    {
        public DatosEstanteria Datos => e;
        public bool Modificada => modificada;
        private readonly double cos = Math.Cos(e.Rotacion * Math.PI / 180);
        private readonly double sen = Math.Sin(e.Rotacion * Math.PI / 180);
        public double Izquierda => e.X - Radio(1, 0);
        public double Derecha => e.X + Radio(1, 0);

        private double Radio(double x, double y) =>
            (Math.Abs(x * cos + y * sen) * e.Ancho + Math.Abs(y * cos - x * sen) * e.Profundidad) / 2;

        // Ejes separadores de ambos rectángulos, en metros como en modelo.ts.
        public double Penetracion(Huella otra)
        {
            var dx = otra.Datos.X - e.X;
            var dy = otra.Datos.Y - e.Y;
            double Solapa(double x, double y) =>
                Radio(x, y) + otra.Radio(x, y) - Math.Abs(dx * x + dy * y);
            return Math.Min(Math.Min(Solapa(cos, sen), Solapa(-sen, cos)),
                Math.Min(Solapa(otra.cos, otra.sen), Solapa(-otra.sen, otra.cos)));
        }
    }

    internal static bool SePisan(DatosEstanteria a, DatosEstanteria b) =>
        new Huella(a, true).Penetracion(new Huella(b, true)) > Epsilon;

    public static string? Error(IEnumerable<DatosEstanteria> nuevas, List<Estanteria> actuales)
    {
        var guardadas = actuales.Where(e => e.Activa).ToDictionary(e => e.Id);
        bool Cambio(DatosEstanteria e) => !guardadas.TryGetValue(e.Id, out var a) ||
            (a.X, a.Y, a.Ancho, a.Profundidad, a.Rotacion) != (e.X, e.Y, e.Ancho, e.Profundidad, e.Rotacion);
        Huella Previa(Huella h)
        {
            var p = guardadas[h.Datos.Id];
            return new(h.Datos with { X = p.X, Y = p.Y, Ancho = p.Ancho, Profundidad = p.Profundidad, Rotacion = p.Rotacion }, false);
        }
        var muebles = nuevas.Select(e => new Huella(e, Cambio(e))).OrderBy(h => h.Izquierda).ToArray();
        static string Codigo(Huella h) => CodigosUbicacion.DeEstanteria(h.Datos.Pasillo, h.Datos.Numero);
        for (var i = 0; i < muebles.Length; i++)
        {
            var a = muebles[i];
            for (var j = i + 1; j < muebles.Length && muebles[j].Izquierda < a.Derecha; j++)
            {
                var b = muebles[j];
                // Conservar los pares históricos intactos al editar otro mueble.
                if (!a.Modificada && !b.Modificada) continue;
                var actual = a.Penetracion(b);
                if (actual <= Epsilon) continue;
                if (!guardadas.ContainsKey(a.Datos.Id) || !guardadas.ContainsKey(b.Datos.Id) ||
                    actual > Previa(a).Penetracion(Previa(b)) + Epsilon)
                    return $"{Codigo(a)} y {Codigo(b)} se superponen. Separá los muebles antes de guardar.";
            }
        }
        return null;
    }
}
