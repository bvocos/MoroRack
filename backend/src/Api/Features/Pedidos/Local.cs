using System.Security.Claims;
using System.Text.Json;
using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

/// <summary>
/// Lo que sale del local, o vuelve a él. <paramref name="Volver"/>: deshacer antes del control, o confirmar que volvió al local
/// lo que sobra porque el pedido se canceló o cambió.
/// </summary>
public sealed record PedidoSaleDelLocal(decimal Cantidad, Guid? IdLectura, bool Volver = false);

public static partial class PedidosEndpoints
{
    /// <summary>
    /// «Sale del local»: un producto marcado Local que sale del local para el pedido. No es un movimiento (el local no tiene
    /// ubicaciones y su stock se calcula): se guarda en la línea y cuenta como retirado. Lo usa quien tiene tomado el pedido,
    /// o cualquiera que pueda armar si salió sin registrar. Si se pide más de lo que el local tendría según Dux, avisa sin
    /// frenar. Con el mismo identificador de lectura no se cuenta dos veces. Queda en la auditoría de la línea.
    /// </summary>
    private static async Task<IResult> DelLocal(Guid id, Guid linea, PedidoSaleDelLocal d, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        if (d.Cantidad is <= 0 or > StockEndpoints.CantidadMaxima || decimal.Round(d.Cantidad, 3) != d.Cantidad)
            return Invalido("cantidad", "La cantidad tiene que ser mayor que cero, con hasta tres decimales.");
        if (d.IdLectura is not { } lectura || lectura == Guid.Empty) return Invalido("idLectura", "Falta la identificación de la lectura.");
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (await Buscar(db, id, ct) is not { } p || p.Lineas.SingleOrDefault(l => l.Id == linea) is not { } l) return Results.NotFound();

        // La misma lectura otra vez (se cortó el wifi): no se cuenta dos veces.
        var clave = lectura.ToString();
        var previa = await db.RegistrosAuditoria.AsNoTracking()
            .Where(r => r.Entidad == "LineaPedido" && r.EntidadId == linea.ToString() && r.DetalleJson.Contains(clave)
                && (r.Accion == Preparacion.SalioDelLocal || r.Accion == Preparacion.VolvioAlLocal || r.Accion == Preparacion.DeshizoDelLocal))
            .Select(r => new { r.Accion, r.DetalleJson }).FirstOrDefaultAsync(ct);
        if (previa is not null)
        {
            var anterior = JsonSerializer.Deserialize<JsonElement>(previa.DetalleJson);
            if (anterior.GetProperty("cantidad").GetDecimal() != d.Cantidad || (previa.Accion != Preparacion.SalioDelLocal) != d.Volver)
                return Conflicto("lecturaRepetida", "Esa lectura ya se registró con otra cantidad.");
            // El aviso de Dux de la primera vez vuelve con el reintento: si no, se perdería con el corte.
            var avisoPrevio = anterior.TryGetProperty("aviso", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
            return Results.Ok(new { repetido = true, aviso = avisoPrevio, pedido = await Detalle(db, p, yo, ct) });
        }

        if (l.ArticuloId is not { } articuloId || l.Estado != EstadoLinea.Emparejada ||
            await db.Articulos.SingleAsync(a => a.Id == articuloId, ct) is not { EnLocal: true } articulo)
            return Conflicto("noLocal", "Este producto no está marcado «Local»: se retira de una ubicación del depósito.");
        var avance = await Preparacion.Avance(db, p, ct);
        var ahora = DateTimeOffset.UtcNow;
        string? aviso = null;
        string accion;
        if (!d.Volver)
        {
            if (p.Cancelado) return Conflicto("cancelado", "El pedido se canceló en Tienda Nube: no se retira nada.");
            if (!p.SalioSinRegistrar)
            {
                if (p.Estado is not (EstadoPedido.PorPreparar or EstadoPedido.Armando)) return Conflicto("estado", "El pedido ya está armado.");
                if (p.ArmandoPorId != yo.IdUsuario() || p.ArmandoDesde <= ahora - TomadoSinActividad)
                    return TomadoPorOtro(p, yo) ? Conflicto("tomado", $"Lo está armando {p.ArmandoPor}.") : Conflicto("sinTomar", "Tomá el pedido para armarlo.");
            }
            var falta = avance[l.Id].Falta;
            if (d.Cantidad > falta)
                return Conflicto("deMas", falta == 0 ? $"De {l.Sku} ya se retiró todo lo del pedido." : $"Del pedido falta sacar {falta:0.###} de {l.Sku}, no {d.Cantidad:0.###}.");
            // Según Dux: es un cálculo, no un conteo. Avisa sin frenar, porque Dux también puede estar mal.
            var local = (await Existencias.De(db, articulo, ct)).Local;
            aviso = local is null ? "Dux no informa stock de este producto: no se sabe cuánto hay en el local."
                : d.Cantidad > local ? $"Según Dux en el local hay {local:0.###}, y salen {d.Cantidad:0.###}. Revisá Dux." : null;
            l.DelLocal += d.Cantidad;
            accion = Preparacion.SalioDelLocal;
            AuditarLinea(db, yo, p, l, accion, new { cantidad = d.Cantidad, idLectura = lectura, localSegunDux = local, aviso });
            if (!p.SalioSinRegistrar) p.ArmandoDesde = ahora;
            avance = await Preparacion.Avance(db, p, ct);
            if (Preparacion.Completo(p, avance) && !Preparacion.HayQueDevolver(avance))
            {
                (p.ArmadoPorId, p.ArmadoPor, p.ArmadoEn) = (yo.IdUsuario(), Nombre(yo), ahora);
                (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
                // Si había salido sin registrar, ya salió: queda despachado.
                if (p.SalioSinRegistrar) (p.Estado, p.SalioSinRegistrar, p.DespachadoEn, p.DespachadoPor) = (EstadoPedido.Despachado, false, ahora, Nombre(yo));
                else p.Estado = EstadoPedido.Armado;
            }
        }
        else
        {
            if (d.Cantidad > l.DelLocal)
                return Conflicto("deMas", l.DelLocal == 0 ? "De este producto no salió nada del local." : $"Del local salieron {l.DelLocal:0.###}, no {d.Cantidad:0.###}.");
            var sobra = avance[l.Id].Sobra;
            if (sobra > 0)
            {
                // Se canceló o cambió en Tienda Nube: alguien confirma que volvió al local.
                if (d.Cantidad > sobra) return Conflicto("deMas", $"Sobran {sobra:0.###}, no {d.Cantidad:0.###}.");
                accion = Preparacion.VolvioAlLocal;
            }
            else
            {
                // Deshacer: sólo antes del control.
                if (p.Cancelado || p.Estado is EstadoPedido.Controlado or EstadoPedido.Despachado || p.EmbalajeJson != null || p.Lineas.Any(x => x.Controlado > 0))
                    return Conflicto("estado", "Ya se empezó a controlar el pedido: no se deshace la salida del local.");
                if (p.Estado is EstadoPedido.PorPreparar or EstadoPedido.Armando && !p.SalioSinRegistrar &&
                    (p.ArmandoPorId != yo.IdUsuario() || p.ArmandoDesde <= ahora - TomadoSinActividad))
                    return TomadoPorOtro(p, yo) ? Conflicto("tomado", $"Lo está armando {p.ArmandoPor}.") : Conflicto("sinTomar", "Tomá el pedido para deshacer.");
                accion = Preparacion.DeshizoDelLocal;
                if (p.Estado == EstadoPedido.Armado)
                {
                    // Vuelve a armarse: lo toma quien deshace.
                    (p.ArmadoPorId, p.ArmadoPor, p.ArmadoEn) = (null, null, null);
                    (p.Estado, p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (EstadoPedido.Armando, yo.IdUsuario(), Nombre(yo), ahora);
                }
                else if (!p.SalioSinRegistrar) p.ArmandoDesde = ahora;
            }
            l.DelLocal -= d.Cantidad;
            AuditarLinea(db, yo, p, l, accion, new { cantidad = d.Cantidad, idLectura = lectura });
            if (accion == Preparacion.VolvioAlLocal) await Preparacion.Destrabar(db, [p], yo.IdUsuario(), Nombre(yo), "Volvió al local lo que sobraba", ct);
        }
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(new { repetido = false, aviso, pedido = await Detalle(db, p, yo, ct) });
    }

    private static void AuditarLinea(AppDbContext db, ClaimsPrincipal yo, Pedido p, LineaPedido l, string accion, object detalle) =>
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            FechaHora = DateTimeOffset.UtcNow, UsuarioId = yo.IdUsuario(), Usuario = Nombre(yo), Accion = accion,
            Entidad = "LineaPedido", EntidadId = l.Id.ToString(), Descripcion = $"Pedido {p.Numero}: {l.Sku ?? l.Nombre}",
            DetalleJson = JsonSerializer.Serialize(detalle, Json),
        });
}
