using Api.Features.Stock;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Deposito;

public record DestinoContenedor(Guid EstanteriaId, int Nivel, int Posicion, bool CaraB);
public record DatosContenedor(Guid Id, string Codigo, string Tipo, double Ancho, double Alto, double Fondo,
    bool Apilable, DestinoContenedor? Destino, double X, double Z);

internal static class Contenedores
{
    private const double Eps = 1e-8;

    internal static async Task<object[]> Leer(AppDbContext db, CancellationToken ct, Guid piso)
    {
        var filas = await (from c in db.Contenedores.AsNoTracking()
                           join u in db.Ubicaciones on c.Id equals u.Id
                           join p in db.Ubicaciones on c.NichoId equals p.Id into padres
                           from p in padres.DefaultIfEmpty()
                           where u.PlantaId == piso
                           orderby u.Codigo
                           select new { c, u.Codigo, padre = p }).ToListAsync(ct);
        if (filas.Count == 0) return [];
        var ocupados = (await Saldos.Calcular(db, filas.Select(f => f.c.Id).ToList(), ct: ct))
            .Select(s => s.UbicacionId).ToHashSet();
        return filas.Select(f => (object)new
        {
            f.c.Id, f.Codigo, f.c.Tipo, f.c.Ancho, f.c.Alto, f.c.Fondo, f.c.Apilable, f.c.X, f.c.Z,
            conStock = ocupados.Contains(f.c.Id),
            destino = f.padre == null ? null : new DestinoContenedor(f.padre.EstanteriaId!.Value,
                f.padre.Nivel!.Value, f.padre.Posicion!.Value, f.padre.CaraB)
        }).ToArray();
    }

    internal static string? ValidarGrupo(List<DatosContenedor> grupo, MedidasHueco medidas)
    {
        foreach (var c in grupo)
        {
            if (c.X + c.Ancho > medidas.Ancho + Eps || c.Z + c.Alto > medidas.Alto + Eps || c.Fondo > medidas.Fondo + Eps)
                return $"{c.Codigo} excede el espacio disponible.";
            var apoyado = c.Z == 0;
            foreach (var b in grupo)
            {
                if (b.Id == c.Id) continue;
                if (c.X < b.X + b.Ancho - Eps && b.X < c.X + c.Ancho - Eps &&
                    c.Z < b.Z + b.Alto - Eps && b.Z < c.Z + c.Alto - Eps)
                    return $"{c.Codigo} y {b.Codigo} se superponen.";
                if (b.Apilable && c.Apilable && b.Z < c.Z && Math.Abs(b.Z + b.Alto - c.Z) <= Eps &&
                    c.X >= b.X - Eps && c.X + c.Ancho <= b.X + b.Ancho + Eps && c.Fondo <= b.Fondo + Eps)
                    apoyado = true;
            }
            if (!apoyado) return $"{c.Codigo} requiere apoyo completo sobre un contenedor apilable. Ambos deben permitir apilamiento.";
        }
        return null;
    }

    // Dentro de la transacción del plano. Los movimientos siempre apuntan al mismo Id.
    internal static async Task<string?> Aplicar(AppDbContext db, PedidoPlano plano, CancellationToken ct, Guid piso)
    {
        var actuales = await db.Contenedores.Where(c => db.Ubicaciones.Any(u => u.Id == c.Id && u.PlantaId == piso)).ToDictionaryAsync(c => c.Id, ct);
        var lista = plano.Contenedores ?? [];
        if (lista.Count == 0 && actuales.Count == 0) return null;
        if (lista.Count > PlanoEndpoints.MaximoUbicaciones || lista.Any(c => c is null || c.Id == Guid.Empty ||
            c.Codigo is null || c.Codigo.Length is < 2 or > 20 || CodigosUbicacion.ErrorCodigoZona(c.Codigo) != null ||
            c.Tipo is not ("Cajon" or "Contenedor") || c.X < 0 || c.Z < 0 || c.Ancho <= 0 || c.Alto <= 0 || c.Fondo <= 0 ||
            !double.IsFinite(c.X + c.Z + c.Ancho + c.Alto + c.Fondo))) return "Revisá los códigos, tipos y medidas de los contenedores.";
        var ids = lista.Select(c => c.Id).ToHashSet();
        var codigos = lista.Select(c => c.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (ids.Count != lista.Count || codigos.Count != lista.Count) return "Hay contenedores con identificador o código repetido.";
        if (actuales.Keys.Any(id => !ids.Contains(id))) return "Faltan contenedores. Retiralos sin borrar su identidad o recargá el plano.";

        var ubicaciones = await db.Ubicaciones.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        if (ubicaciones.Values.Any(u => u.PlantaId != piso && (ids.Contains(u.Id) || u.Activa && codigos.Contains(u.Codigo)))) return "Contenedor o código usado en otra planta.";
        var padres = ubicaciones.Values.Where(u => u.PlantaId == piso && u.Activa && u.EstanteriaId.HasValue)
            .ToDictionary(u => new DestinoContenedor(u.EstanteriaId!.Value, u.Nivel!.Value, u.Posicion!.Value, u.CaraB));
        if (ubicaciones.Values.Any(u => !u.EsContenedor && u.Activa && codigos.Contains(u.Codigo)))
            return "El código de un contenedor coincide con una ubicación del plano.";
        var altas = lista.Where(c => !actuales.ContainsKey(c.Id)).Select(c => c.Codigo).ToList();
        if (altas.Count > 0 && await db.Articulos.AnyAsync(a => altas.Contains(a.Codigo) || a.CodigosBarra.Any(b => altas.Contains(b)), ct))
            return "El código de barras ya identifica un producto.";
        var grupos = lista.Where(c => c.Destino != null).GroupBy(c => c.Destino!).ToArray();
        var usados = grupos.Select(g => g.Key.EstanteriaId).ToHashSet();
        var medidas = plano.Estanterias!.Where(e => usados.Contains(e.Id) && e.Mueble?.Almacena != false)
            .SelectMany(e => MedidasHueco.De(e).Select(m => (Clave: new DestinoContenedor(e.Id, m.Nivel, m.Posicion, m.B), m.Medidas)))
            .ToDictionary(m => m.Clave, m => m.Medidas);
        var nichos = new List<Guid>();
        foreach (var grupo in grupos)
        {
            if (!padres.TryGetValue(grupo.Key, out var padre) || !medidas.TryGetValue(grupo.Key, out var hueco))
                return $"Reubicá o retirá {grupo.First().Codigo}. El nicho de destino no existe o tiene medidas incompatibles.";
            var error = ValidarGrupo(grupo.ToList(), hueco);
            if (error != null) return $"{padre.Codigo} · {error}";
            nichos.Add(padre.Id);
        }
        if (nichos.Count > 0 && (await Saldos.Calcular(db, nichos, ct: ct)).Count > 0)
            return "Mové primero el stock suelto del nicho. No se puede mezclar con contenedores.";
        foreach (var d in lista)
        {
            if (!actuales.TryGetValue(d.Id, out var c))
            {
                if (ubicaciones.ContainsKey(d.Id)) return "El identificador ya existe.";
                db.Add(new Ubicacion { PlantaId = piso, Id = d.Id, Codigo = d.Codigo, EsContenedor = true, CreadaEn = DateTimeOffset.UtcNow });
                c = new Contenedor { Id = d.Id, Tipo = d.Tipo };
                db.Add(c);
            }
            else if (ubicaciones[d.Id].Codigo != d.Codigo || c.Tipo != d.Tipo)
                return "El código y el tipo de un contenedor existente son permanentes.";
            c.NichoId = d.Destino == null ? null : padres[d.Destino].Id;
            (c.Ancho, c.Alto, c.Fondo, c.Apilable, c.X, c.Z) = (d.Ancho, d.Alto, d.Fondo, d.Apilable, d.X, d.Z);
        }
        return null;
    }
}
