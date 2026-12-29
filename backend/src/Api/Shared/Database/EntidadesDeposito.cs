using Api.Features.Deposito;

namespace Api.Shared.Database;

/// <summary>
/// El depósito: uno solo por ahora. Las medidas van en metros; X crece hacia la derecha, Y hacia abajo en el plano y la
/// altura es Z. Todo lo que se dibuja encima (sectores, estanterías y zonas) se ubica por su centro y su giro.
/// </summary>
public sealed class Plano : Entidad
{
    public static readonly Guid IdUnico = new("de905170-0000-0000-0000-000000000001");

    public string Nombre { get; set; } = "";
    public double Ancho { get; set; }
    public double Largo { get; set; }
    public double Alto { get; set; }
    /// <summary>
    /// La forma real, si no es un rectángulo: los puntos en orden, como texto [[x,y],…] (ver <see cref="Features.Deposito.Contorno"/>).
    /// Con contorno, el ancho y el largo salen de sus puntos.
    /// </summary>
    public string? Contorno { get; set; }
    public string? Exclusiones { get; set; }
    /// <summary>Sube con cada guardado del plano. Quien guarda con una versión vieja recibe 409 y no pisa nada.</summary>
    public int Version { get; set; }

    // El croquis: la imagen está en CroquisImagen; acá, cómo se apoya sobre el plano.
    public string? CroquisTipo { get; set; }
    public int? CroquisAnchoPx { get; set; }
    public int? CroquisAltoPx { get; set; }
    /// <summary>Huella del archivo (SHA-256, abreviada): la auditoría registra que cambió la imagen, nunca su contenido.</summary>
    public string? CroquisHuella { get; set; }
    /// <summary>Metros que mide un píxel de la imagen.</summary>
    public double CroquisEscala { get; set; } = 0.02;
    /// <summary>Dónde cae, en metros, la esquina superior izquierda de la imagen.</summary>
    public double CroquisX { get; set; }
    public double CroquisY { get; set; }
    public double CroquisOpacidad { get; set; } = 0.5;

    public override string Etiqueta => Nombre;
}

/// <summary>
/// El archivo del croquis. Va en la base porque el disco del contenedor se pierde en cada despliegue. No es una
/// <see cref="Entidad"/>: así la auditoría nunca copia la imagen.
/// </summary>
public sealed class CroquisImagen
{
    public Guid Id { get; set; } = Plano.IdUnico;
    public string Tipo { get; set; } = "";
    public byte[] Datos { get; set; } = [];
    public DateTimeOffset SubidaEn { get; set; }
}

public sealed class Sector : Entidad
{
    public Guid PlantaId { get; set; } = Plano.IdUnico;
    public string Nombre { get; set; } = "";
    /// <summary>#rrggbb.</summary>
    public string Color { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Ancho { get; set; }
    public double Largo { get; set; }
    public double Rotacion { get; set; }

    public override string Etiqueta => $"Sector {Nombre}";
}

// Metadatos locales por variante. La sincronización con Dux no escribe en esta tabla.
public sealed class MedidaArticulo : Entidad
{
    public double? Ancho { get; set; }
    public double? Alto { get; set; }
    public double? Fondo { get; set; }
    public double? PesoKg { get; set; }
    public string Origen { get; set; } = "Desconocida";
    public bool Giro { get; set; }
    public int? Capas { get; set; }
    public override string Etiqueta => $"Medidas de {Id}";
}

public sealed class Contenedor : Entidad
{
    // La clave compartida vincula la pieza con su propia ubicación de inventario.
    public Guid? NichoId { get; set; }
    public string Tipo { get; set; } = "";
    public double Ancho { get; set; }
    public double Alto { get; set; }
    public double Fondo { get; set; }
    public double X { get; set; }
    public double Z { get; set; }
    public bool Apilable { get; set; }
    public override string Etiqueta => $"{Tipo} {Id}";
}

/// <summary>
/// Un mueble con niveles (el 1 es el de abajo) y posiciones por nivel. Sus ubicaciones se generan solas. No se borra:
/// al quitarla queda inactiva, igual que sus ubicaciones.
/// </summary>
public sealed class Estanteria : Entidad
{
    public Guid PlantaId { get; set; } = Plano.IdUnico;
    public int Pasillo { get; set; }
    public int Numero { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Grados, en el sentido de las agujas del reloj visto desde arriba.</summary>
    public double Rotacion { get; set; }
    /// <summary>El frente: por donde se toma la mercadería.</summary>
    public double Ancho { get; set; }
    public double Profundidad { get; set; }
    public double Alto { get; set; }
    // Espacio libre de un nivel en cm. Sin medición se usan las dimensiones nominales.
    public double? AnchoUtilCm { get; set; }
    public double? AlturaUtilCm { get; set; }
    public string? DistribucionInterna { get; set; }
    public string? ConfiguracionMueble { get; set; }
    public int Niveles { get; set; }
    public int PosicionesPorNivel { get; set; } = 1;
    public Guid? SectorId { get; set; }
    public bool Activa { get; set; } = true;

    public override string Etiqueta => CodigosUbicacion.DeEstanteria(Pasillo, Numero);
}

/// <summary><c>Piso</c>: piso o pallet. <c>Sector</c>: la ubicación propia de un sector (ver <see cref="Zona.SectorId"/>).</summary>
public enum TipoZona { Recepcion, Embalaje, Cuarentena, Salon, Piso, Sector }

/// <summary>Un lugar del piso que no es una estantería, con su propio código escaneable. Al quitarla queda inactiva.</summary>
public sealed class Zona : Entidad
{
    public Guid PlantaId { get; set; } = Plano.IdUnico;
    public TipoZona Tipo { get; set; }
    public string Nombre { get; set; } = "";
    public string Codigo { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Ancho { get; set; }
    public double Largo { get; set; }
    public double Rotacion { get; set; }
    public bool Activa { get; set; } = true;
    /// <summary>
    /// Si es la ubicación de un sector: para guardar «en el sector» sin un estante exacto. No se dibuja como zona; el plano la
    /// sincroniza con su sector (nombre, medidas y giro) y queda inactiva si se quita el sector.
    /// </summary>
    public Guid? SectorId { get; set; }

    public override string Etiqueta => SectorId is null ? $"Zona {Nombre}" : $"Sector {Nombre}";
}

/// <summary>
/// Un lugar donde se guarda algo: una posición de un nivel de una estantería, o una zona. La genera el plano. Conserva su
/// Id aunque cambie el código y nunca se borra (la fase 4 la va a referenciar): si deja de existir, queda inactiva.
/// No es una <see cref="Entidad"/>: un guardado puede tocar miles, y la auditoría ya registra el cambio de la estantería.
/// </summary>
public sealed class Ubicacion
{
    public Guid PlantaId { get; set; } = Plano.IdUnico;
    public bool EsContenedor { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Único entre las activas.</summary>
    public string Codigo { get; set; } = "";
    public Guid? EstanteriaId { get; set; }
    public Guid? ZonaId { get; set; }
    public int? Nivel { get; set; }
    public int? Posicion { get; set; }
    // Sólo la segunda ubicación independiente. La compartida conserva la clave histórica.
    public bool CaraB { get; set; }
    public bool Activa { get; set; } = true;
    /// <summary>El código que tiene la etiqueta pegada. Si no coincide con <see cref="Codigo"/>, hay que reimprimirla.</summary>
    public string? CodigoImpreso { get; set; }
    public DateTimeOffset? ImpresaEn { get; set; }
    public DateTimeOffset CreadaEn { get; set; }
}

public sealed class Planta
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Establecimiento { get; set; } = "Principal";
    public string Nombre { get; set; } = "Planta baja";
    public int Orden { get; set; }
    public int NivelFisico { get; set; }
    public string? FuncionOperativa { get; set; }
    public double Elevacion { get; set; }
    public double? ConexionX { get; set; }
    public double? ConexionY { get; set; }
    public bool Archivada { get; set; }
}
