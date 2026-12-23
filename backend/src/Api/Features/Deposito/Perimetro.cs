using System.Text.Json;

namespace Api.Features.Deposito;

internal sealed class Perimetro
{
    private const double Eps = 1e-9;
    private readonly List<List<Punto>> anillos = [];

    public static List<List<Punto>>? Leer(string? datos) =>
        datos is null ? null : JsonSerializer.Deserialize<List<List<Punto>>>(datos);

    public static string? Serializar(List<List<Punto>>? huecos) =>
        huecos is { Count: > 0 } ? JsonSerializer.Serialize(huecos.Select(h => Contorno.Redondear(h))) : null;

    private static IEnumerable<(Punto A, Punto B)> Lados(List<Punto> puntos)
    {
        for (var i = 0; i < puntos.Count; i++) yield return (puntos[i], puntos[(i + 1) % puntos.Count]);
    }

    private static bool Dentro(List<Punto> puntos, Punto p)
    {
        var dentro = false;
        foreach (var (a, b) in Lados(puntos))
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y))
                dentro = !dentro;
        return dentro;
    }

    public string? Preparar(DatosPlano d, double maximo)
    {
        anillos.Add(d.Contorno is null
            ? [new(0, 0), new(d.Ancho, 0), new(d.Ancho, d.Largo), new(0, d.Largo)]
            : Contorno.Redondear(d.Contorno));
        if (d.Exclusiones?.Sum(h => h?.Count ?? 0) > 500) return "Las exclusiones admiten hasta 500 puntos en total.";
        foreach (var puntos in d.Exclusiones ?? [])
        {
            if (puntos is null || puntos.Any(p => p is null)) return "Faltan puntos de la exclusión.";
            var h = Contorno.Redondear(puntos);
            if (Contorno.Error(h, maximo) is { } error) return error;
            foreach (var otro in anillos)
            {
                var exterior = otro == anillos[0];
                if (Dentro(otro, h[0]) != exterior || (!exterior && Dentro(h, otro[0])) ||
                    Lados(h).Any(p => Lados(otro).Any(q => Contorno.SeTocan(p.A, p.B, q.A, q.B))))
                    return "Cada exclusión debe estar dentro del plano sin tocar otras exclusiones ni las paredes.";
            }
            anillos.Add(h);
        }
        return null;
    }

    // Mismos tres ejes separadores que en perimetro.ts. El contacto es válido.
    public bool Admite(DatosEstanteria e)
    {
        var centro = new Punto(e.X, e.Y);
        var (s, c) = Math.SinCos(e.Rotacion * Math.PI / 180);
        bool Separa(Punto a, Punto b, double x, double y)
        {
            var radio = (Math.Abs(x * c + y * s) * e.Ancho + Math.Abs(y * c - x * s) * e.Profundidad) / 2;
            double Proyectar(Punto p) => (p.X - e.X) * x + (p.Y - e.Y) * y;
            var u = Proyectar(a);
            var v = Proyectar(b);
            return Math.Min(u, v) >= radio - Eps || Math.Max(u, v) <= -radio + Eps;
        }
        foreach (var forma in anillos)
        {
            if (Dentro(forma, centro) != (forma == anillos[0])) return false;
            foreach (var (a, b) in Lados(forma))
            {
                var x = a.Y - b.Y;
                var y = b.X - a.X;
                var l = Math.Sqrt(x * x + y * y);
                if (!Separa(a, b, c, s) && !Separa(a, b, -s, c) && !Separa(a, b, x / l, y / l)) return false;
            }
        }
        return true;
    }
}
