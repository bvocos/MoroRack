using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Api.Tests;

public sealed class UsuariosTests(BasePrueba datos) : IClassFixture<BasePrueba>
{
    private const string Provisoria = "Provisoria-123";

    private static object Persona(string usuario, string perfil = "armador", bool activo = true, string? password = null, object? ajustes = null, string? nombre = null) =>
        new { nombre = nombre ?? usuario, nombreUsuario = usuario, password, perfil, activo, ajustes = ajustes ?? new { } };

    private static async Task<Guid> Crear(HttpClient admin, string usuario, string perfil = "armador", object? ajustes = null)
    {
        var r = await admin.PostAsJsonAsync("/api/usuarios", Persona(usuario, perfil, password: Provisoria, ajustes: ajustes));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<HttpStatusCode> Estado(HttpClient c, string ruta) => (await c.GetAsync(ruta)).StatusCode;

    [Fact]
    public async Task Sin_sesion_es_401_y_con_la_password_provisoria_solo_se_puede_cambiarla()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var anonimo = api.CreateClient();
        foreach (var ruta in new[] { "/api/sesion", "/api/usuarios", "/api/auditoria", "/api/sistema/modulos", "/api/sistema/estado" })
            Assert.Equal(HttpStatusCode.Unauthorized, await Estado(anonimo, ruta));

        var admin = await api.Sesion("admin");
        await Crear(admin, "provisorio");
        var c = api.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await ApiPrueba.Entrar(c, "PROVISORIO", Provisoria)).StatusCode);
        Assert.True((await c.GetFromJsonAsync<JsonElement>("/api/sesion")).GetProperty("debeCambiarPassword").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, await Estado(c, "/api/sistema/modulos"));
        async Task<HttpStatusCode> Cambiar(string actual, string nueva) =>
            (await c.PostAsJsonAsync("/api/sesion/password", new { passwordActual = actual, passwordNueva = nueva })).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Cambiar("otra-cosa", "Nueva-12345"));
        Assert.Equal(HttpStatusCode.BadRequest, await Cambiar(Provisoria, "corta"));
        Assert.Equal(HttpStatusCode.BadRequest, await Cambiar(Provisoria, Provisoria));
        Assert.Equal(HttpStatusCode.OK, await Cambiar(Provisoria, "Nueva-12345"));
        Assert.Equal(HttpStatusCode.OK, await Estado(c, "/api/sistema/modulos"));
        Assert.True((await c.GetFromJsonAsync<JsonElement>("/api/sistema/estado")).GetProperty("baseDeDatos").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, await Estado(c, "/api/no-existe"));
    }

    [Fact]
    public async Task Los_permisos_se_aplican_en_el_momento_sin_volver_a_entrar()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var id = await Crear(admin, "permisos");
        var c = await api.Sesion("permisos", Provisoria);
        Assert.Equal(HttpStatusCode.Forbidden, await Estado(c, "/api/auditoria"));
        Assert.Equal(HttpStatusCode.Forbidden, await Estado(c, "/api/usuarios"));

        var ajustes = new Dictionary<string, bool> { ["auditoria.ver"] = true };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/usuarios/{id}", Persona("permisos", ajustes: ajustes))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Estado(c, "/api/auditoria"));
        // Ver la auditoría no habilita a administrar usuarios.
        Assert.Equal(HttpStatusCode.Forbidden, await Estado(c, "/api/usuarios"));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/usuarios/{id}", Persona("permisos"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await Estado(c, "/api/auditoria"));

        var invalido = await admin.PutAsJsonAsync($"/api/usuarios/{id}", Persona("permisos", ajustes: new Dictionary<string, bool> { ["no.existe"] = true }));
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
    }

    [Fact]
    public async Task Desactivar_o_cambiar_la_password_cierra_las_sesiones_abiertas()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var id = await Crear(admin, "saliente");
        var c = await api.Sesion("saliente", Provisoria);
        var otroEquipo = await api.Sesion("saliente", Provisoria);

        var cambio = await c.PostAsJsonAsync("/api/sesion/password", new { passwordActual = ApiPrueba.PasswordPropia, passwordNueva = "Tercera-12345" });
        Assert.Equal(HttpStatusCode.OK, cambio.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Estado(c, "/api/sesion"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Estado(otroEquipo, "/api/sesion"));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/usuarios/{id}", Persona("saliente", activo: false))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await Estado(c, "/api/sesion"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await ApiPrueba.Entrar(api.CreateClient(), "saliente", "Tercera-12345")).StatusCode);
    }

    [Fact]
    public async Task Cinco_intentos_fallidos_bloquean_y_un_administrador_destraba()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var id = await Crear(admin, "olvidadizo");
        var c = api.CreateClient();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await ApiPrueba.Entrar(c, "olvidadizo", "nada-que-ver")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await ApiPrueba.Entrar(c, "olvidadizo", Provisoria)).StatusCode);
        await admin.PutAsJsonAsync($"/api/usuarios/{id}", Persona("olvidadizo", password: "Otra-provisoria-1"));
        Assert.Equal(HttpStatusCode.OK, (await ApiPrueba.Entrar(c, "olvidadizo", "Otra-provisoria-1")).StatusCode);
    }

    [Fact]
    public async Task No_se_repite_el_usuario_sin_distinguir_mayusculas()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        await Crear(admin, "unico");
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/usuarios", Persona("UNICO", password: Provisoria))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/usuarios", Persona("con espacio", "jefe", password: "corta"))).StatusCode);
    }

    [Fact]
    public async Task La_auditoria_dice_que_cambio_y_nunca_muestra_contrasenas()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var id = await Crear(admin, "auditado");
        await admin.PutAsJsonAsync($"/api/usuarios/{id}", Persona("auditado", "recepcion", nombre: "Señora Ñandú", password: "Secretisima-99"));
        // Guardar sin cambios no deja registro.
        await admin.PutAsJsonAsync($"/api/usuarios/{id}", Persona("auditado", "recepcion", nombre: "Señora Ñandú"));

        var hoy = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-3)).ToString("yyyy-MM-dd");
        var r = await admin.GetFromJsonAsync<JsonElement>($"/api/auditoria?buscar={Uri.EscapeDataString("señora ñandú")}&desde={hoy}&hasta={hoy}");
        var registro = Assert.Single(r.GetProperty("registros").EnumerateArray());
        Assert.Equal(("admin", "Cambio"), (registro.GetProperty("usuario").GetString(), registro.GetProperty("accion").GetString()));
        var detalle = registro.GetProperty("detalleJson").GetString()!;
        var perfil = JsonDocument.Parse(detalle).RootElement.GetProperty("Perfil");
        Assert.Equal(("armador", "recepcion"), (perfil.GetProperty("antes").GetString(), perfil.GetProperty("ahora").GetString()));
        Assert.Contains("Contraseña", detalle);

        var todo = await (await admin.GetAsync("/api/auditoria")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Secretisima", todo);
        Assert.DoesNotContain("PasswordHash", todo);
        Assert.DoesNotContain("SelloSeguridad", todo);
    }
}

/// <summary>Bases propias: estos casos dependen de cuántos administradores hay.</summary>
public sealed class AdministradoresTests(BasePrueba datos) : IClassFixture<BasePrueba>
{
    [Fact]
    public async Task Siempre_queda_un_administrador()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        object P(string usuario, string perfil, string? password = null) => new { nombre = usuario, nombreUsuario = usuario, password, perfil, activo = true };
        await admin.PostAsJsonAsync("/api/usuarios", P("segundo", "administrador", ApiPrueba.PasswordInicial));
        var segundo = await api.Sesion("segundo");
        var ids = (await admin.GetFromJsonAsync<JsonElement[]>("/api/usuarios"))!
            .ToDictionary(u => u.GetProperty("nombreUsuario").GetString()!, u => u.GetProperty("id").GetGuid());

        // Nadie se quita el acceso a sí mismo.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/usuarios/{ids["admin"]}", P("admin", "consulta"))).StatusCode);
        // Los dos se lo quitan al otro a la vez: uno sólo lo logra.
        var respuestas = await Task.WhenAll(
            admin.PutAsJsonAsync($"/api/usuarios/{ids["segundo"]}", P("segundo", "consulta")),
            segundo.PutAsJsonAsync($"/api/usuarios/{ids["admin"]}", P("admin", "consulta")));
        Assert.Single(respuestas, r => r.StatusCode == HttpStatusCode.NoContent);
    }
}

public sealed class PrimerInicioTests(BasePrueba datos) : IClassFixture<BasePrueba>
{
    [Fact]
    public async Task Sin_password_inicial_configurada_no_se_crea_un_usuario_con_una_conocida()
    {
        if (!datos.Disponible) return;
        await using (var sinPassword = new ApiPrueba(datos.Conexion, passwordInicial: null))
            Assert.Equal(HttpStatusCode.Unauthorized, (await ApiPrueba.Entrar(sinPassword.CreateClient(), "admin", "Admin123!")).StatusCode);
        await using var api = new ApiPrueba(datos.Conexion);
        Assert.Equal(HttpStatusCode.OK, (await ApiPrueba.Entrar(api.CreateClient(), "admin", ApiPrueba.PasswordInicial)).StatusCode);
    }
}
