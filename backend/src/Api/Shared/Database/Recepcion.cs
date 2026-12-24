namespace Api.Shared.Database;

public sealed class Recepcion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Origen { get; set; } = "";
    public string Referencia { get; set; } = "";
    public Guid UbicacionId { get; set; }
    public string Estado { get; set; } = "Abierta";
    public DateTimeOffset Actualizada { get; set; }
    public string Responsable { get; set; } = "";
    public int Version { get; set; }
    public List<LineaRecepcion> Lineas { get; set; } = [];
}

public sealed class LineaRecepcion
{
    public Guid RecepcionId { get; set; }
    public Guid ArticuloId { get; set; }
    public decimal Esperada { get; set; }
    public decimal Recibida { get; set; }
    public decimal Controlada { get; set; }
    public decimal Danada { get; set; }
    public decimal Almacenada { get; set; }
}
