using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Api.Features.Deposito;

public enum TipoMueble { Rack, Modular, Mesa, Cajones }

/// <summary>Sin configuración, una estantería histórica sigue siendo un rack.</summary>
public sealed record Mobiliario(TipoMueble Tipo, string? ColorSuperficie = null,
    bool? EstanteInferior = null, bool? MostrarCajones = null, AccesoRack? Acceso = null,
    Guid? Estacion = null, string? Superficie = null, bool? EstanteSuperior = null, List<AccesorioMesa>? Accesorios = null)
{
    [JsonIgnore]
    public bool Almacena => Tipo switch
    {
        TipoMueble.Rack or TipoMueble.Modular or TipoMueble.Cajones => true,
        _ => false
    };

    public bool Valido() => (Acceso is null || Tipo == TipoMueble.Rack) && Tipo switch
    {
        TipoMueble.Mesa => EstanteInferior.HasValue && MostrarCajones is null &&
            ColorSuperficie is not null && Regex.IsMatch(ColorSuperficie, @"\A#[0-9A-Fa-f]{6}\z"),
        TipoMueble.Cajones => MostrarCajones.HasValue && ColorSuperficie is null && EstanteInferior is null,
        TipoMueble.Rack or TipoMueble.Modular => ColorSuperficie is null && EstanteInferior is null && MostrarCajones is null,
        _ => false
    };

    private static readonly JsonSerializerOptions Opciones = new() { Converters = { new JsonStringEnumConverter<TipoMueble>() } };
    public static Mobiliario? Leer(string? valor) => valor is null ? null : JsonSerializer.Deserialize<Mobiliario>(valor, Opciones);
    public string Serializar() => JsonSerializer.Serialize(this, Opciones);
}
