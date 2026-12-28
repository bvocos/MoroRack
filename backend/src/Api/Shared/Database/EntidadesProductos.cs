namespace Api.Shared.Database;

/// <summary>
/// Lo que se guarda en un estante: un ítem de Dux o, si tiene talles o colores, cada uno de ellos. Lo escribe sólo la
/// sincronización. Nunca se borra (las ubicaciones y los movimientos lo van a referenciar): si deja de venir, queda inactivo.
/// </summary>
public sealed class Articulo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>El <c>cod_item</c> de Dux: el SKU. Con talles o colores, lo comparten varios artículos.</summary>
    public string Codigo { get; set; } = "";
    /// <summary>El <c>id_det_item</c> de Dux: identifica el talle y color dentro del código.</summary>
    public long? IdDetalle { get; set; }
    public string Nombre { get; set; } = "";
    public string? Talle { get; set; }
    public string? Color { get; set; }
    public List<string> CodigosBarra { get; set; } = [];
    /// <summary>Disponible en el depósito según Dux, tal cual (puede ser negativo). Null = Dux no informa stock.</summary>
    public decimal? Stock { get; set; }
    /// <summary>Está habilitado en Dux.</summary>
    public bool Activo { get; set; } = true;
    /// <summary>Código, nombre, talle, color y códigos de barra en minúsculas y sin acentos.</summary>
    public string Busqueda { get; set; } = "";

    // Lo que sigue lo decide el depósito, no Dux: la sincronización nunca lo toca.
    /// <summary>Dónde va siempre, si tiene un lugar propio. Es opcional: se puede guardar también en otras.</summary>
    public Guid? UbicacionFijaId { get; set; }
    public string? MarcaLocal { get; set; }
    public string? CategoriaLocal { get; set; }
    /// <summary>Servicios, envíos e insumos: no ocupan lugar en el depósito, no se guardan y no cuentan contra Dux.</summary>
    public bool NoSeGuarda { get; set; }
    /// <summary>
    /// Está físicamente en el local. No tiene ubicación en el plano ni movimientos: lo que hay ahí se calcula (stock de Dux, más
    /// lo pagado que falta sacar, menos lo ubicado). Puede estar a la vez en el depósito. No va junto con <see cref="NoSeGuarda"/>.
    /// </summary>
    public bool EnLocal { get; set; }
    /// <summary>Desde cuándo está marcado Local (la última vez que se marcó). Vacío si no está marcado.</summary>
    public DateTimeOffset? EnLocalDesde { get; set; }
    /// <summary>La primera vez que pasó al local. Se conserva aunque después se quite la marca: dice si alguna vez se exhibió.</summary>
    public DateTimeOffset? PrimeraVezLocal { get; set; }
    /// <summary>La última vez que pasó al local. Se conserva aunque después se quite la marca.</summary>
    public DateTimeOffset? UltimaVezLocal { get; set; }
}

/// <summary>Conexión con Dux: una sola fila.</summary>
public sealed class ConexionDux : Entidad
{
    public static readonly Guid IdUnico = new("d0c5d0c5-0000-0000-0000-000000000001");
    public const int FrecuenciaMinima = 5;
    public const int FrecuenciaMaxima = 1440;

    public string? TokenCifrado { get; set; }
    public string? TokenUltimos4 { get; set; }
    public long? IdDeposito { get; set; }
    public string? Deposito { get; set; }
    /// <summary>Sincronización automática. La manual funciona igual en pausa.</summary>
    public bool Activa { get; set; } = true;
    public int FrecuenciaMinutos { get; set; } = 10;

    public override string Etiqueta => "Dux";
}

public enum EstadoSincronizacion { EnCurso, Exitosa, Fallida }

/// <summary>Registro de cada lectura de Dux.</summary>
public sealed class SincronizacionDux
{
    public long Id { get; set; }
    public DateTimeOffset Inicio { get; set; }
    public DateTimeOffset? Fin { get; set; }
    public EstadoSincronizacion Estado { get; set; }
    /// <summary>Quién la pidió; «automática» si fue el sistema.</summary>
    public string Origen { get; set; } = "";
    public int Leidos { get; set; }
    public int Nuevos { get; set; }
    public int Cambiados { get; set; }
    public int DadosDeBaja { get; set; }
    public string? Error { get; set; }
    /// <summary>No se aplicó porque faltaban demasiados artículos: se puede aceptar a mano.</summary>
    public bool PideConfirmacion { get; set; }
}
