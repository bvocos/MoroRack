namespace Api.Shared.Database;

public enum MotivoMovimiento
{
    /// <summary>Entra al depósito: de afuera a una ubicación.</summary>
    Guardar,
    /// <summary>De una ubicación a otra.</summary>
    Mover,
    /// <summary>Sale del depósito: de una ubicación a afuera.</summary>
    Retirar,
    /// <summary>Revierte otro movimiento (<see cref="Movimiento.DeshaceId"/>).</summary>
    Deshacer,
    /// <summary>Corrige el saldo de una ubicación con lo contado en «Contar todo»: no edita los anteriores. No se deshace.</summary>
    Ajuste,
}

/// <summary>
/// Mercadería que cambia de lugar: quién, cuándo, qué, cuánto, de dónde y a dónde. El saldo de una ubicación es la suma de
/// sus movimientos. Nada se edita ni se borra (la base lo impide con un disparador): un error se corrige con otro movimiento.
/// No es una <see cref="Entidad"/>: el movimiento ya es el registro.
/// </summary>
public sealed class Movimiento
{
    public Guid? RecepcionId { get; set; }
    public long Id { get; set; }
    public DateTimeOffset FechaHora { get; set; }
    public Guid? UsuarioId { get; set; }
    /// <summary>Con el que entró, para leer el historial sin buscar al usuario.</summary>
    public string Usuario { get; set; } = "";
    public Guid ArticuloId { get; set; }
    /// <summary>Siempre positiva. Con decimales: el césped va por metro.</summary>
    public decimal Cantidad { get; set; }
    /// <summary>De dónde sale. Null: de afuera del depósito.</summary>
    public Guid? DesdeId { get; set; }
    /// <summary>A dónde va. Null: afuera del depósito.</summary>
    public Guid? HaciaId { get; set; }
    public MotivoMovimiento Motivo { get; set; }
    public string? Nota { get; set; }
    /// <summary>El movimiento que éste revierte. Cada uno se puede deshacer una sola vez.</summary>
    public long? DeshaceId { get; set; }
    /// <summary>Quedó en una gaveta que ya tenía otro artículo: con el permiso para hacerlo, o al deshacer.</summary>
    public bool OtroArticuloEnLaGaveta { get; set; }
    /// <summary>
    /// Lo genera la web por cada lectura. Si se corta el wifi y la respuesta no llega, el reintento manda el mismo: el
    /// movimiento no se registra dos veces.
    /// </summary>
    public Guid? IdLectura { get; set; }
    /// <summary>El producto de un pedido por el que se retiró (o se devolvió) la mercadería. Al deshacer, se copia del original.</summary>
    public Guid? LineaPedidoId { get; set; }
}
