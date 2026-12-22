using Api.Shared.Permisos;

namespace Api.Tests;

public sealed class PermisosTests
{
    [Fact]
    public void Los_ajustes_agregan_y_quitan_sobre_el_perfil()
    {
        Assert.DoesNotContain("auditoria.ver", CatalogoPermisos.Efectivos(Perfiles.Armador, new Dictionary<string, bool>()));
        Assert.Contains("auditoria.ver", CatalogoPermisos.Efectivos(Perfiles.Armador, new Dictionary<string, bool> { ["auditoria.ver"] = true }));
        Assert.DoesNotContain("viejo.permiso", CatalogoPermisos.Efectivos(Perfiles.Armador, new Dictionary<string, bool> { ["viejo.permiso"] = true }));
    }

    [Fact]
    public void Al_administrador_no_se_le_quitan_permisos() =>
        Assert.Contains("auditoria.ver", CatalogoPermisos.Efectivos(Perfiles.Administrador, new Dictionary<string, bool> { ["auditoria.ver"] = false }));
}
