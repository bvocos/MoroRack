using System.Text.Json;

namespace Api.Features.Deposito;

/// <summary>Un punto del plano, en metros.</summary>
public sealed record Punto(double X, double Y);

/// <summary>
/// La forma real del depósito: un polígono cerrado, con los puntos en orden (el último se une con el primero). Sin
/// contorno el depósito es el rectángulo de ancho por largo.
/// </summary>
public static class Contorno
{
    public const int MinimoPuntos = 3;
    public const int MaximoPuntos = 100;
    private const double Tolerancia = 1e-9;

    /// <summary>Al milímetro: lo que se mide con la cinta, sin arrastrar errores de coma flotante.</summary>
    public static List<Punto> Redondear(IEnumerable<Punto> puntos) =>
        puntos.Select(p => new Punto(Math.Round(p.X, 3) + 0, Math.Round(p.Y, 3) + 0)).ToList();

    /// <summary>El problema del contorno, o null si está bien.</summary>
    public static string? Error(IReadOnlyList<Punto> puntos, double maximo)
    {
        if (puntos.Count is < MinimoPuntos or > MaximoPuntos) return $"El contorno lleva de {MinimoPuntos} a {MaximoPuntos} puntos.";
        for (var i = 0; i < puntos.Count; i++)
        {
            var p = puntos[i];
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || p.X < 0 || p.Y < 0 || p.X > maximo || p.Y > maximo)
                return $"El punto {i + 1} del contorno tiene que estar entre 0 y {maximo} metros.";
        }
        for (var i = 0; i < puntos.Count; i++)
        {
            var siguiente = (i + 1) % puntos.Count;
            if (puntos[i] == puntos[siguiente]) return $"Los puntos {i + 1} y {siguiente + 1} del contorno son el mismo.";
        }
        if (LadosQueSeCruzan(puntos) is var (a, b)) return $"Los lados {a + 1} y {b + 1} del contorno se cruzan.";
        if (Math.Abs(Area(puntos)) < 0.01) return "El contorno no encierra ninguna superficie.";
        return null;
    }

    /// <summary>
    /// El primer par de lados que se tocan sin ser vecinos, o dos vecinos que se superponen (el contorno vuelve sobre sí
    /// mismo). El lado i va del punto i al siguiente.
    /// </summary>
    public static (int, int)? LadosQueSeCruzan(IReadOnlyList<Punto> puntos)
    {
        var n = puntos.Count;
        for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n; j++)
            {
                var (a1, a2, b1, b2) = (puntos[i], puntos[(i + 1) % n], puntos[j], puntos[(j + 1) % n]);
                var vecinos = j == i + 1 || (i == 0 && j == n - 1);
                if (!vecinos) { if (SeTocan(a1, a2, b1, b2)) return (i, j); continue; }
                // Comparten un punto: sólo está mal si siguen uno sobre el otro.
                var (comun, otroA, otroB) = j == i + 1 ? (a2, a1, b2) : (a1, a2, b1);
                if (Math.Abs(Cruz(comun, otroA, otroB)) < Tolerancia &&
                    (otroA.X - comun.X) * (otroB.X - comun.X) + (otroA.Y - comun.Y) * (otroB.Y - comun.Y) > 0) return (i, j);
            }
        return null;
    }

    /// <summary>Área con signo (fórmula del cordón).</summary>
    public static double Area(IReadOnlyList<Punto> puntos)
    {
        double suma = 0;
        for (var i = 0; i < puntos.Count; i++)
        {
            var (p, q) = (puntos[i], puntos[(i + 1) % puntos.Count]);
            suma += p.X * q.Y - q.X * p.Y;
        }
        return suma / 2;
    }

    private static double Cruz(Punto o, Punto a, Punto b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    private static bool Sobre(Punto a, Punto b, Punto p) =>
        Math.Min(a.X, b.X) - Tolerancia <= p.X && p.X <= Math.Max(a.X, b.X) + Tolerancia &&
        Math.Min(a.Y, b.Y) - Tolerancia <= p.Y && p.Y <= Math.Max(a.Y, b.Y) + Tolerancia;

    /// <summary>Si dos segmentos tienen algún punto en común, aunque sea un extremo.</summary>
    internal static bool SeTocan(Punto a1, Punto a2, Punto b1, Punto b2)
    {
        var (d1, d2, d3, d4) = (Cruz(b1, b2, a1), Cruz(b1, b2, a2), Cruz(a1, a2, b1), Cruz(a1, a2, b2));
        if (((d1 > Tolerancia && d2 < -Tolerancia) || (d1 < -Tolerancia && d2 > Tolerancia)) &&
            ((d3 > Tolerancia && d4 < -Tolerancia) || (d3 < -Tolerancia && d4 > Tolerancia))) return true;
        return (Math.Abs(d1) <= Tolerancia && Sobre(b1, b2, a1)) || (Math.Abs(d2) <= Tolerancia && Sobre(b1, b2, a2)) ||
               (Math.Abs(d3) <= Tolerancia && Sobre(a1, a2, b1)) || (Math.Abs(d4) <= Tolerancia && Sobre(a1, a2, b2));
    }

    // En la base va como texto, [[x,y],…]: compacto y siempre escrito igual, así la auditoría sólo registra cambios reales.
    public static string? AGuardar(IReadOnlyList<Punto>? puntos) =>
        puntos is null ? null : JsonSerializer.Serialize(puntos.Select(p => new[] { p.X, p.Y }));

    public static List<Punto>? Leer(string? guardado) =>
        guardado is null ? null : JsonSerializer.Deserialize<double[][]>(guardado)!.Select(p => new Punto(p[0], p[1])).ToList();
}
