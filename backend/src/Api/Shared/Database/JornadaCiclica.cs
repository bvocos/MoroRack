namespace Api.Shared.Database;

public sealed class JornadaCiclica
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Criterio { get; set; } = "";
    public string Valor { get; set; } = "";
    public string Nombre { get; set; } = "";
    public Guid OperarioId { get; set; }
    public string Operario { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public int Dias { get; set; }
    public string Estado { get; set; } = "Programada";
    public int Version { get; set; }
    public long Revision { get; set; }
    public List<ConteoCiclico> Lineas { get; set; } = [];
}

public sealed class ConteoCiclico
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JornadaId { get; set; }
    public Guid UbicacionId { get; set; }
    public string Lugar { get; set; } = "";
    public Guid? ArticuloId { get; set; }
    public string Producto { get; set; } = "";
    public decimal Saldo { get; set; }
    public decimal? Cantidad { get; set; }
    public bool Completa { get; set; }
    public bool Recontar { get; set; }
    public DateTimeOffset? ContadaEn { get; set; }
    public Guid? ContadaPor { get; set; }
    public string? Usuario { get; set; }
}
