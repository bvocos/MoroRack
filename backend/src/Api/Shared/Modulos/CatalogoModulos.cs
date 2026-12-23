using Api.Features.Auditoria;
using Api.Features.Deposito;
using Api.Features.Productos;
using Api.Features.Sistema;
using Api.Features.Stock;
using Api.Features.Usuarios;

namespace Api.Shared.Modulos;

/// <summary>Único lugar donde se enchufan los módulos.</summary>
public static class CatalogoModulos
{
    public static readonly IReadOnlyList<IModulo> Instalados = [new ModuloSistema(), new ModuloUsuarios(), new ModuloAuditoria(), new ModuloProductos(), new ModuloDeposito(), new ModuloStock()];

    /// <summary>Lo que falta construir (docs/plan.md). Al instalar un módulo, se quita de acá.</summary>
    public static readonly IReadOnlyList<FichaModulo> Planificados =
    [
        new("pedidos", "Pedidos de Tienda Nube", "Qué falta preparar, dónde está y control al embalar.", 5, EstadoModulo.Planificado),
        new("recepcion", "Recepción y cuarentena", "Ingreso de mercadería, etiquetas y productos con problemas.", 6, EstadoModulo.Planificado),
        new("conteos", "Conteos y rotación", "Conteo diario por ubicación y clasificación ABC.", 7, EstadoModulo.Planificado),
    ];

    public static IEnumerable<FichaModulo> Fichas => Instalados.Select(m => m.Ficha).Concat(Planificados).OrderBy(f => f.Fase);
}
