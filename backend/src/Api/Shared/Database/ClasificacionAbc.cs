namespace Api.Shared.Database;

public sealed class PlanAbc
{
    public int Id { get; set; } = 1;
    public int Dias { get; set; } = 90;
    public string Metrica { get; set; } = "Unidades";
    public int HastaA { get; set; } = 80;
    public int HastaB { get; set; } = 95;
    public int Minimo { get; set; } = 2;
    public int CadaDias { get; set; }
    public DateTimeOffset? Calculado { get; set; }
    public int Version { get; set; }
}

public sealed class ResultadoAbc
{
    public string Id { get; set; } = "";
    public Guid? ArticuloId { get; set; }
    public string Sku { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string? Clase { get; set; }
    public string? Excepcion { get; set; }
    public string? Motivo { get; set; }
    public decimal Unidades { get; set; }
    public int Salidas { get; set; }
    public bool Vigente { get; set; }
}
