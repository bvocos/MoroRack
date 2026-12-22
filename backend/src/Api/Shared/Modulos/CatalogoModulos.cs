using Api.Features.Sistema;

namespace Api.Shared.Modulos;

/// <summary>Único lugar donde se enchufan los módulos.</summary>
public static class CatalogoModulos
{
    public static readonly IReadOnlyList<IModulo> Instalados = [new ModuloSistema()];

    /// <summary>Lo que falta construir (docs/plan.md). Al instalar un módulo, se quita de acá.</summary>
    public static readonly IReadOnlyList<FichaModulo> Planificados =
    [
        new("usuarios", "Usuarios y permisos", "Quién entra y qué puede hacer cada uno.", 1, EstadoModulo.Planificado),
        new("productos", "Productos desde Dux", "SKU, nombre, talle, color y stock, leídos de Dux.", 2, EstadoModulo.Planificado),
        new("deposito", "Plano del depósito", "Croquis, estanterías, ubicaciones con código y vista 3D.", 3, EstadoModulo.Planificado),
        new("ubicaciones", "Stock por ubicación", "Qué hay en cada lugar; guardar y mover con la pistola.", 4, EstadoModulo.Planificado),
        new("pedidos", "Pedidos de Tienda Nube", "Qué falta preparar, dónde está y control al embalar.", 5, EstadoModulo.Planificado),
        new("recepcion", "Recepción y cuarentena", "Ingreso de mercadería, etiquetas y productos con problemas.", 6, EstadoModulo.Planificado),
        new("conteos", "Conteos y rotación", "Conteo diario por ubicación y clasificación ABC.", 7, EstadoModulo.Planificado),
    ];

    public static IEnumerable<FichaModulo> Fichas => Instalados.Select(m => m.Ficha).Concat(Planificados).OrderBy(f => f.Fase);
}
