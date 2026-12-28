namespace Api.Shared.Database;

/// <summary>Conexión con Tienda Nube: una sola fila. La configura un administrador; el secreto y el token van cifrados.</summary>
/// <summary>Cómo se conectó la tienda.</summary>
public enum ModoConexionTiendaNube
{
    /// <summary>Una aplicación del portal de socios (OAuth, con App ID y Client Secret, y webhooks).</summary>
    Portal,
    /// <summary>Una «aplicación a medida» creada en el administrador de la tienda: un token directo, sin webhooks.</summary>
    AMedida,
}

public sealed class ConexionTiendaNube : Entidad
{
    public static readonly Guid IdUnico = new("7e0d7e0d-0000-0000-0000-000000000001");

    public ModoConexionTiendaNube Modo { get; set; } = ModoConexionTiendaNube.Portal;

    /// <summary>El «App ID» de la aplicación en el portal de socios de Tienda Nube.</summary>
    public string? IdAplicacion { get; set; }
    /// <summary>El «Client Secret»: canjea el código de autorización y firma los webhooks.</summary>
    public string? SecretoCifrado { get; set; }
    public string? SecretoUltimos4 { get; set; }
    public string? TokenCifrado { get; set; }
    public string? TokenUltimos4 { get; set; }
    /// <summary>El <c>user_id</c> que devuelve Tienda Nube al conectar: el Id de la tienda.</summary>
    public long? IdTienda { get; set; }
    /// <summary>El nombre de la tienda, para confirmar que es la correcta.</summary>
    public string? NombreTienda { get; set; }
    /// <summary>Los permisos que dio la tienda, separados por coma (por ejemplo, «read_orders,read_products»).</summary>
    public string? Alcances { get; set; }
    public DateTimeOffset? ConectadaEn { get; set; }
    /// <summary>Lee los pedidos sola (webhooks y revisión cada 5 minutos). Se prende después del diagnóstico.</summary>
    public bool Activa { get; set; }

    public override string Etiqueta => "Tienda Nube";
}

/// <summary>
/// Cómo va la lectura de pedidos. Aparte de la conexión porque cambia cada 5 minutos y no es un cambio de una persona: no va
/// a la auditoría.
/// </summary>
public sealed class RevisionTiendaNube
{
    public static readonly Guid IdUnico = new("7e0d7e0d-0000-0000-0000-000000000002");
    public Guid Id { get; set; } = IdUnico;
    /// <summary>Desde cuándo se cargaron los pedidos: lo pagado antes de esto que llegue después ya estaba embalado o despachado.</summary>
    public DateTimeOffset? CargaInicialEn { get; set; }
    /// <summary>La fecha de modificación más nueva leída: la próxima revisión pide desde acá (con un margen).</summary>
    public DateTimeOffset? ModificadosDesde { get; set; }
    public DateTimeOffset? UltimaRevisionEn { get; set; }
    /// <summary>La última revisión que terminó bien: si pasan más de 15 minutos sin una, se avisa.</summary>
    public DateTimeOffset? UltimaExitosaEn { get; set; }
    public string? UltimoError { get; set; }
    /// <summary>La última vez que se volvieron a leer por Id los pedidos sin despachar (una vez al publicar y después cada hora).</summary>
    public DateTimeOffset? RelecturaEn { get; set; }
}

/// <summary>El <c>state</c> de una autorización: de un solo uso, de la persona y la sesión que la pidieron, y con vencimiento.</summary>
public sealed class EstadoAutorizacion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>SHA-256 del valor: el valor mismo sólo viaja en la dirección de autorización.</summary>
    public string Huella { get; set; } = "";
    public Guid UsuarioId { get; set; }
    /// <summary>El sello de seguridad de la sesión que lo pidió: si cambia la contraseña o se cierra, deja de valer.</summary>
    public string Sello { get; set; } = "";
    /// <summary>SHA-256 de la cookie que se le dio a este navegador al pedirlo: el callback tiene que volver al mismo.</summary>
    public string HuellaNavegador { get; set; } = "";
    public DateTimeOffset VenceEn { get; set; }
    public DateTimeOffset? UsadoEn { get; set; }
}

/// <summary>El resultado de revisar los últimos pedidos pagados antes de activar la lectura. Sin datos de compradores.</summary>
public sealed class DiagnosticoTiendaNube
{
    public long Id { get; set; }
    public DateTimeOffset FechaHora { get; set; }
    public string Usuario { get; set; } = "";
    public string ResultadoJson { get; set; } = "{}";
}

/// <summary>
/// Un webhook recibido. Es sólo un aviso: al procesarlo se lee el pedido de la API. Puede llegar repetido o fuera de orden.
/// </summary>
public sealed class AvisoTiendaNube
{
    public long Id { get; set; }
    public string Evento { get; set; } = "";
    public long? IdRecurso { get; set; }
    public DateTimeOffset RecibidoEn { get; set; }
    public DateTimeOffset? ProcesadoEn { get; set; }
    public int Intentos { get; set; }
    public string? Error { get; set; }
    /// <summary>Sólo para los de privacidad: los Id de pedidos a borrar o informar. Nunca el correo ni el teléfono.</summary>
    public string? PedidosJson { get; set; }
}

public enum EstadoPedido
{
    /// <summary>Pagado, nadie lo empezó.</summary>
    PorPreparar,
    /// <summary>Una persona lo está juntando (tiene el pedido tomado).</summary>
    Armando,
    /// <summary>Se retiró todo del estante.</summary>
    Armado,
    /// <summary>Otra persona volvió a escanear todo.</summary>
    Controlado,
    /// <summary>Salió: lo dice Tienda Nube o se marcó acá.</summary>
    Despachado,
}

/// <summary>
/// Un pedido pagado de Tienda Nube. Del comprador sólo se guarda el nombre: nada de correo, teléfono, dirección ni notas.
/// No es una <see cref="Entidad"/>: lo escribe la lectura de Tienda Nube y no va a la auditoría.
/// </summary>
public sealed class Pedido
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long IdTiendaNube { get; set; }
    public long Numero { get; set; }
    public string? Comprador { get; set; }
    public DateTimeOffset CreadoEnTienda { get; set; }
    public DateTimeOffset? PagadoEn { get; set; }
    public DateTimeOffset ModificadoEnTienda { get; set; }
    /// <summary>Los estados de Tienda Nube tal cual: <c>status</c>, <c>payment_status</c> y <c>shipping_status</c>.</summary>
    public string EstadoTienda { get; set; } = "";
    public string PagoTienda { get; set; } = "";
    public string? EnvioTienda { get; set; }
    /// <summary>Lo retira el comprador en un local de la tienda (no se envía). Una sucursal del correo es un envío.</summary>
    public bool Retiro { get; set; }
    /// <summary>El nombre de la forma de entrega en Tienda Nube («Empire Padel», «Correo Argentino a sucursal»).</summary>
    public string? FormaEntrega { get; set; }
    /// <summary>
    /// Quién lo trajo a mano por número (sólo el administrador), aunque Tienda Nube ya lo tuviera embalado: mientras Tienda
    /// Nube no lo despache, «embalado» no lo deja como «salió sin registrar».
    /// </summary>
    public string? TraidoPor { get; set; }
    public DateTimeOffset IngresoEn { get; set; }

    public EstadoPedido Estado { get; set; }
    /// <summary>Desde cuándo está en ese estado: lo pone AppDbContext cada vez que cambia.</summary>
    public DateTimeOffset? EstadoDesde { get; set; }
    /// <summary>Desde cuándo Tienda Nube tiene ese estado de envío (la fecha de modificación del pedido cuando se vio el cambio).</summary>
    public DateTimeOffset? EnvioTiendaDesde { get; set; }
    /// <summary>Se canceló o se devolvió el pago en Tienda Nube.</summary>
    public bool Cancelado { get; set; }
    /// <summary>
    /// «Falta registrar de dónde salió»: Tienda Nube lo despachó sin que se registrara el retiro acá y alguno de sus productos
    /// tiene stock ubicado. Queda despachado; nunca se descuenta solo. (Antes también se marcaba al embalar.)
    /// </summary>
    public bool SalioSinRegistrar { get; set; }

    public Guid? ArmandoPorId { get; set; }
    public string? ArmandoPor { get; set; }
    /// <summary>La última vez que quien lo tiene tomado hizo algo: pasado un rato sin actividad, otro lo puede tomar.</summary>
    public DateTimeOffset? ArmandoDesde { get; set; }
    public Guid? ArmadoPorId { get; set; }
    public string? ArmadoPor { get; set; }
    public DateTimeOffset? ArmadoEn { get; set; }
    public string? EmbalajeJson { get; set; }
    public Guid? ControladoPorId { get; set; }
    public string? ControladoPor { get; set; }
    public DateTimeOffset? ControladoEn { get; set; }
    /// <summary>Lo controló quien lo armó: sólo puede un administrador, y queda a la vista.</summary>
    public bool ControloQuienArmo { get; set; }
    public string? DespachadoPor { get; set; }
    public DateTimeOffset? DespachadoEn { get; set; }

    public List<LineaPedido> Lineas { get; set; } = [];
    /// <summary>Control de concurrencia (xmin de PostgreSQL).</summary>
    public uint Version { get; set; }
}

public enum EstadoLinea
{
    /// <summary>Se sabe qué artículo es.</summary>
    Emparejada,
    /// <summary>El SKU no da con un artículo, o da con varios y la variante no alcanza para elegir.</summary>
    SinEmparejar,
    /// <summary>Un kit: lo revisa una persona.</summary>
    Kit,
    /// <summary>Una persona decidió que no sale del depósito (por ejemplo, un servicio).</summary>
    NoSeArma,
}

public enum ComoSeEmparejo { Codigo, Variante, Elegido }

/// <summary>Un producto del pedido.</summary>
public sealed class LineaPedido
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PedidoId { get; set; }
    /// <summary>El <c>id</c> del producto dentro del pedido en Tienda Nube.</summary>
    public long IdTiendaNube { get; set; }
    public long? IdProducto { get; set; }
    public long? IdVariante { get; set; }
    public string? Sku { get; set; }
    public string Nombre { get; set; } = "";
    /// <summary>Los valores de la variante (talle, color), como los manda Tienda Nube, separados por « / ».</summary>
    public string? Variante { get; set; }
    public decimal Cantidad { get; set; }
    /// <summary>Sigue en el pedido. Si Tienda Nube la quita y ya se había retirado algo, queda para devolverlo.</summary>
    public bool Vigente { get; set; } = true;
    public EstadoLinea Estado { get; set; }
    public ComoSeEmparejo? Como { get; set; }
    public Guid? ArticuloId { get; set; }
    /// <summary>Por qué no se emparejó, para el que tiene que elegir.</summary>
    public string? Motivo { get; set; }
    /// <summary>Lo que ya se volvió a escanear al controlar.</summary>
    public decimal Controlado { get; set; }
    /// <summary>
    /// Lo que salió del local para esta línea (sólo productos marcados Local). No es un movimiento: el local no tiene
    /// ubicaciones y su stock se calcula. Cuenta como retirado para armar, embalar, la conciliación y el cálculo del local.
    /// </summary>
    public decimal DelLocal { get; set; }
}

/// <summary>
/// La dirección de la foto de un producto de Tienda Nube (sólo la dirección: la imagen queda en Tienda Nube). Una fila por
/// variante con su foto, o la del producto si la variante no tiene, y otra con <see cref="IdVariante"/> 0 para el producto.
/// Se actualiza una vez por día.
/// </summary>
public sealed class FotoTiendaNube
{
    public long IdProducto { get; set; }
    /// <summary>0: el producto.</summary>
    public long IdVariante { get; set; }
    /// <summary>Null: Tienda Nube no tiene foto, o ya no tiene el producto.</summary>
    public string? Url { get; set; }
    public DateTimeOffset ActualizadaEn { get; set; }
}

/// <summary>El artículo que alguien eligió para una variante de Tienda Nube: la próxima vez se empareja solo.</summary>
public sealed class EleccionVariante
{
    public long IdVariante { get; set; }
    public Guid ArticuloId { get; set; }
    public string Usuario { get; set; } = "";
    public DateTimeOffset FechaHora { get; set; }
}
