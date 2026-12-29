namespace Api.Shared.Database;

/// <summary>
/// Qué se hace con un ajuste aprobado. Simulación: no sale nada a Dux. Prueba: sale sólo uno, de un producto y una unidad.
/// Activo: salen todos. Lo cambia sólo un Administrador y queda en la auditoría.
/// </summary>
public enum ModoAjustesDux { Simulacion, Prueba, Activo }

public enum EstadoAjusteDux
{
    /// <summary>Espera la aprobación de un Administrador.</summary>
    Pendiente,
    /// <summary>Un Administrador lo descartó, con motivo, o lo reemplazó un conteo más nuevo.</summary>
    Descartado,
    /// <summary>Al aprobar, Dux había cambiado o el conteo era viejo: hay que contar de nuevo.</summary>
    ContarDeNuevo,
    /// <summary>Se está mandando: nadie más lo puede tomar.</summary>
    Enviando,
    /// <summary>Se mandó y no se sabe si Dux lo registró (503, corte, respuesta dudosa). Se busca por su código antes de reintentar.</summary>
    SinConfirmar,
    /// <summary>Dux lo registró y, al releer, quedó como se esperaba.</summary>
    Verificado,
    /// <summary>Dux lo registró, pero al releer el stock no dio lo esperado: lo revisa una persona.</summary>
    Revisar,
    /// <summary>Dux lo rechazó (403, 409, 400): no se registró.</summary>
    Rechazado,
    /// <summary>Aprobado en Simulación: lo que se habría mandado, sin mandar nada.</summary>
    Simulado,
}

/// <summary>Cómo se mandan los ajustes a Dux: una sola fila. El depósito es el de la conexión con Dux.</summary>
public sealed class ConfiguracionAjustesDux
{
    public static readonly Guid IdUnico = new("ad5ad5ad-0000-0000-0000-000000000001");
    public Guid Id { get; set; } = IdUnico;
    public ModoAjustesDux Modo { get; set; } = ModoAjustesDux.Simulacion;
    public long? IdSucursal { get; set; }
    public string? Sucursal { get; set; }
    public long? IdPersonal { get; set; }
    public string? Personal { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public string? ModificadoPor { get; set; }
    /// <summary>Control de concurrencia (xmin de PostgreSQL).</summary>
    public uint Version { get; set; }
}

/// <summary>
/// «Contar todo» de un producto: lo contado en cada ubicación y en el local, con lo que esperaban MoroRack y Dux en ese momento.
/// Sólo se guarda completo (confirmado «esto es todo lo que hay»). No se edita.
/// </summary>
public sealed class ConteoTotal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ArticuloId { get; set; }
    public DateTimeOffset FechaHora { get; set; }
    public Guid? UsuarioId { get; set; }
    public string Usuario { get; set; } = "";
    /// <summary>La lectura de la pantalla: un reintento por un corte de wifi no lo registra dos veces.</summary>
    public Guid IdLectura { get; set; }
    public decimal ContadoDeposito { get; set; }
    /// <summary>Null: no está marcado Local.</summary>
    public decimal? ContadoLocal { get; set; }
    /// <summary>Disponible según Dux, leído al confirmar. Null: Dux no informó stock (no se calcula la diferencia).</summary>
    public decimal? StockDux { get; set; }
    /// <summary>Lo pagado sin retirar en ese momento.</summary>
    public decimal Pendiente { get; set; }
    /// <summary>
    /// Unidades ya vendidas por Mercado Libre o en el local que todavía no salieron (Dux ya las descontó). No incluye los
    /// pedidos de Tienda Nube, que están en <see cref="Pendiente"/>. No supera lo contado.
    /// </summary>
    public decimal VendidasSinSalir { get; set; }
    /// <summary>
    /// Los ingresos/egresos y ajustes de stock de ese producto que Dux tenía ese día al contar (sus números, en JSON). Dux
    /// da sólo la fecha, sin hora: al aprobar, uno que no estaba es posterior al conteo. Null: no se pudieron leer y no se aprueba.
    /// </summary>
    public string? MovimientosDux { get; set; }
    /// <summary>Contado (depósito + local) − vendidas sin salir − (Dux + pendiente). Null sin stock de Dux.</summary>
    public decimal? Diferencia { get; set; }
    /// <summary>Por ubicación: lo que tenía MoroRack y lo contado.</summary>
    public string DetalleJson { get; set; } = "[]";
}

/// <summary>La diferencia de un conteo con Dux, para mandar como ingreso o egreso. Nunca se manda dos veces.</summary>
public sealed class AjusteDux
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConteoId { get; set; }
    public Guid ArticuloId { get; set; }
    public string CodItem { get; set; } = "";
    public long? IdDetItem { get; set; }
    /// <summary>Positiva: INGRESO; negativa: EGRESO. Se manda el valor absoluto, nunca el total.</summary>
    public decimal Diferencia { get; set; }
    public EstadoAjusteDux Estado { get; set; }
    /// <summary>Único por ajuste: con él se busca en Dux si quedó registrado.</summary>
    public string CodExterno { get; set; } = "";
    public DateTimeOffset CreadoEn { get; set; }
    public string CreadoPor { get; set; } = "";
    public string? AprobadoPor { get; set; }
    public DateTimeOffset? AprobadoEn { get; set; }
    public ModoAjustesDux? Modo { get; set; }
    /// <summary>Cuándo lo tomó un proceso para revisarlo y mandarlo: si pasó el plazo, quedó colgado y se puede retomar.</summary>
    public DateTimeOffset? TomadoEn { get; set; }
    /// <summary>Qué proceso lo tiene tomado: justo antes de mandar se comprueba en la base que siga siendo el mismo.</summary>
    public Guid? Toma { get; set; }
    /// <summary>Cuándo se mandó el POST (se guarda antes de mandarlo). Null: no se mandó, o Dux lo rechazó sin registrarlo.</summary>
    public DateTimeOffset? EnviadoEn { get; set; }
    public long? IdIngresoEgreso { get; set; }
    /// <summary>Por qué se descartó, se pidió contar de nuevo, o qué respondió Dux.</summary>
    public string? Motivo { get; set; }
    /// <summary>El stock de Dux esperado después del ajuste, y el que se leyó al verificar.</summary>
    public decimal? StockEsperado { get; set; }
    public decimal? StockVerificado { get; set; }
    public uint Version { get; set; }
}
