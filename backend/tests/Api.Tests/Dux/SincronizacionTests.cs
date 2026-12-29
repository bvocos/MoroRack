using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Api.Tests.Dux;

/// <summary>De la carga del token a la búsqueda, contra el Dux falso. Una base por prueba: la conexión es una sola.</summary>
public sealed class SincronizacionTests : IAsyncLifetime
{
    private readonly BasePrueba datos = new();
    private readonly ServidorDuxFalso dux = new();
    private readonly RegistroCapturado registro = new();
    private ApiPrueba api = null!;
    private HttpClient admin = null!;

    public async Task InitializeAsync()
    {
        await datos.InitializeAsync();
        if (!datos.Disponible) return;
        api = new ApiPrueba(datos.Conexion, servicios: s =>
        {
            s.AddHttpClient<DuxCliente>().ConfigurePrimaryHttpMessageHandler(() => dux);
            s.AddSingleton<EsperaDux>(new EsperaRegistrada());
            s.AddSingleton<ILoggerProvider>(registro);
        });
        admin = await api.Sesion("admin");
    }

    public async Task DisposeAsync()
    {
        if (!datos.Disponible) return;
        await Servicio.EnCurso;
        await api.DisposeAsync();
        await datos.DisposeAsync();
    }

    private ServicioDux Servicio => api.Services.GetRequiredService<ServicioDux>();

    private async Task Conectar(long deposito = 1)
    {
        (await admin.PutAsJsonAsync("/api/dux/token", new { token = ServidorDuxFalso.TokenDePrueba })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/dux", new { idDeposito = deposito, activa = true, frecuenciaMinutos = 10 })).EnsureSuccessStatusCode();
        await Servicio.EnCurso;
    }

    private async Task<JsonElement> Sincronizar(bool aceptarFaltantes = false)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsJsonAsync("/api/dux/sincronizar", new { aceptarFaltantes })).StatusCode);
        await Servicio.EnCurso;
        return (await admin.GetFromJsonAsync<JsonElement>("/api/dux/estado")).GetProperty("ultima");
    }

    private async Task<List<(string Codigo, string? Talle, decimal? Stock)>> Buscar(string consulta)
    {
        var r = await admin.GetFromJsonAsync<JsonElement>($"/api/productos?{consulta}");
        return r.GetProperty("articulos").EnumerateArray().Select(a => (a.GetProperty("codigo").GetString()!, a.GetProperty("talle").GetString(),
            a.GetProperty("stock").ValueKind == JsonValueKind.Null ? (decimal?)null : a.GetProperty("stock").GetDecimal())).ToList();
    }

    [Fact]
    public async Task Trae_articulos_con_talle_y_el_stock_del_deposito_elegido_y_se_buscan_o_escanean()
    {
        if (!datos.Disponible) return;
        dux.Items.Add(ServidorDuxFalso.Item("PAL-1", 100, 7, "Paleta de Pádel Vértex", codigosBarra: ["7791111111111"]));
        dux.Items.Add(ServidorDuxFalso.Item("PAL-2", 100, 0, "Paleta agotada"));
        dux.Items.Add(ServidorDuxFalso.Item("PAL-3", 100, 5, "Paleta deshabilitada", habilitado: false));
        dux.Items.Add(ServidorDuxFalso.ItemConDetalles("REM", 100, (11, "M", "Negro", 2, "779001"), (12, "L", "Negro", 4, null)));
        await Conectar();

        Assert.Equal([("PAL-2", null, 0m), ("PAL-1", null, 7m), ("REM", "M", 2m), ("REM", "L", 4m)], (await Buscar("")).OrderBy(a => a.Codigo != "PAL-2").ThenBy(a => a.Codigo).ThenBy(a => a.Stock));
        Assert.Equal(["PAL-1"], (await Buscar("buscar=padel%20VERTEX")).Select(a => a.Codigo));
        Assert.Equal(3, (await Buscar("conStock=true")).Count);
        // Escaneados: exacto, y aunque no haya stock.
        Assert.Equal([("PAL-1", null, 7m)], await Buscar("buscar=7791111111111&conStock=true"));
        Assert.Equal([("REM", "M", 2m)], await Buscar("buscar=779001"));
        Assert.Equal([("PAL-2", null, 0m)], await Buscar("buscar=PAL-2&conStock=true"));
        Assert.Empty(await Buscar("buscar=no%20existe"));

        var estado = await admin.GetFromJsonAsync<JsonElement>("/api/dux/estado");
        Assert.Equal((4, 3, 1), (estado.GetProperty("articulos").GetInt32(), estado.GetProperty("conStock").GetInt32(), estado.GetProperty("conStockSinCodigoBarra").GetInt32()));
        // Sólo se leyó de Dux: el cliente no tiene otra cosa que GET, y no se pidió ninguna lista de precio.
        Assert.All(dux.PedidosA("v2/items"), p => Assert.Null(p.Parametro("id_lista_precio")));
    }

    [Fact]
    public async Task Actualiza_en_el_lugar_y_da_de_baja_lo_que_ya_no_viene()
    {
        if (!datos.Disponible) return;
        dux.Items.Add(ServidorDuxFalso.Item("A", 100, 1));
        dux.Items.Add(ServidorDuxFalso.Item("B", 100, 1));
        await Conectar();
        async Task<Guid> Id(string codigo) => (await admin.GetFromJsonAsync<JsonElement>($"/api/productos?buscar={codigo}")).GetProperty("articulos")[0].GetProperty("id").GetGuid();
        var (idA, idB) = (await Id("A"), await Id("B"));

        dux.Poner(ServidorDuxFalso.Item("A", 100, -3));
        dux.Items.RemoveAll(i => i.CodItem == "B");
        var ultima = await Sincronizar();
        Assert.Equal((0, 1, 1), (ultima.GetProperty("nuevos").GetInt32(), ultima.GetProperty("cambiados").GetInt32(), ultima.GetProperty("dadosDeBaja").GetInt32()));
        Assert.Equal([("A", null, -3m)], await Buscar(""));
        Assert.Equal(idA, await Id("A"));

        // Si vuelve, es el mismo artículo; y sin cambios no se toca nada.
        dux.Poner(ServidorDuxFalso.Item("B", 100, 9));
        await Sincronizar();
        Assert.Equal(idB, await Id("B"));
        Assert.Equal(0, (await Sincronizar()).GetProperty("cambiados").GetInt32());
    }

    [Fact]
    public async Task La_sincronizacion_no_pisa_la_ubicacion_fija_ni_la_marca_de_no_se_guarda()
    {
        if (!datos.Disponible) return;
        dux.Items.Add(ServidorDuxFalso.Item("FIJO", 100, 1, "Con lugar propio"));
        dux.Items.Add(ServidorDuxFalso.Item("ENVIO", 100, 0, "Envío a domicilio"));
        await Conectar();
        async Task<JsonElement> Articulo(string codigo) => (await admin.GetFromJsonAsync<JsonElement>($"/api/stock/lectura?codigo={codigo}")).GetProperty("articulos")[0];
        var version = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("version").GetInt32();
        var rack = new { id = Guid.NewGuid(), pasillo = 1, numero = 1, x = 2, y = 2, rotacion = 0, ancho = 1.5, profundidad = 0.5, alto = 2, niveles = 1, posicionesPorNivel = 1 };
        var plano = new { nombre = "Depósito", ancho = 20, largo = 12, alto = 4, croquisEscala = 0.02, croquisOpacidad = 0.5 };
        (await admin.PutAsJsonAsync("/api/deposito", new { version, confirmarReimpresion = true, plano, estanterias = new[] { rack } })).EnsureSuccessStatusCode();
        var nivel = (await admin.GetFromJsonAsync<JsonElement[]>("/api/deposito/ubicaciones"))![0].GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/stock/articulos/{(await Articulo("FIJO")).GetProperty("id")}/configuracion", new { ubicacionFijaId = nivel, noSeGuarda = false })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/stock/articulos/{(await Articulo("ENVIO")).GetProperty("id")}/configuracion", new { ubicacionFijaId = (Guid?)null, noSeGuarda = true })).EnsureSuccessStatusCode();

        dux.Poner(ServidorDuxFalso.Item("FIJO", 100, 8, "Con lugar propio, nuevo nombre"));
        dux.Poner(ServidorDuxFalso.Item("ENVIO", 100, 5, "Envío a domicilio"));
        Assert.Equal(2, (await Sincronizar()).GetProperty("cambiados").GetInt32());
        var fijo = await Articulo("FIJO");
        Assert.Equal((8m, nivel), (fijo.GetProperty("stockDux").GetDecimal(), fijo.GetProperty("ubicacionFija").GetProperty("id").GetGuid()));
        Assert.True((await Articulo("ENVIO")).GetProperty("noSeGuarda").GetBoolean());
    }

    [Fact]
    public async Task La_sincronizacion_no_pisa_la_marca_de_local()
    {
        if (!datos.Disponible) return;
        dux.Items.Add(ServidorDuxFalso.Item("EXHIBIDO", 100, 4, "Paleta en exhibición"));
        await Conectar();
        async Task<JsonElement> Articulo() => (await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=EXHIBIDO")).GetProperty("articulos")[0];
        var id = (await Articulo()).GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { id }, enLocal = true })).EnsureSuccessStatusCode();

        dux.Poner(ServidorDuxFalso.Item("EXHIBIDO", 100, 6, "Paleta en exhibición, nuevo nombre"));
        Assert.Equal(1, (await Sincronizar()).GetProperty("cambiados").GetInt32());
        var leido = await Articulo();
        Assert.Equal(6m, leido.GetProperty("stockDux").GetDecimal());
        Assert.True(leido.GetProperty("enLocal").GetBoolean());
        var producto = await admin.GetFromJsonAsync<JsonElement>($"/api/stock/articulos/{id}");
        Assert.Equal(6m, producto.GetProperty("local").GetProperty("cantidad").GetDecimal());
    }

    [Fact]
    public async Task Cada_sincronizacion_deja_una_sola_linea_con_resultado_leidos_y_duracion()
    {
        if (!datos.Disponible) return;
        for (var i = 0; i < 60; i++) dux.Items.Add(ServidorDuxFalso.Item($"L{i:D2}", 100, 1));
        await Conectar();
        dux.Fallar(p => p.Ruta == "v2/items" && p.Offset == 50, _ => ServidorDuxFalso.Error(HttpStatusCode.InternalServerError, "ERROR", "Se cayó"));
        await Sincronizar();

        var lineas = registro.Lineas.Where(l => l.Categoria == typeof(SincronizadorDux).FullName).ToList();
        Assert.Equal(2, lineas.Count);
        Assert.Equal(LogLevel.Information, lineas[0].Nivel);
        Assert.Matches(@"^Sincronización con Dux \(.+\): exitosa, 60 artículos leídos en \d+[.,]\d s", lineas[0].Mensaje);
        Assert.Equal(LogLevel.Warning, lineas[1].Nivel);
        Assert.Matches(@"^Sincronización con Dux \(.+\): fallida, 0 artículos leídos en \d+[.,]\d s\. .*Se cayó", lineas[1].Mensaje);
        // Fuera de Development, ni las consultas a la base ni cada pedido a Dux van al registro.
        Assert.DoesNotContain(registro.Lineas, l => l.Nivel < LogLevel.Warning &&
            (l.Categoria.StartsWith("Microsoft.EntityFrameworkCore") || l.Categoria.StartsWith("System.Net.Http.HttpClient")));
    }

    [Fact]
    public async Task Si_falla_una_pagina_no_cambia_nada_y_se_ve_el_motivo()
    {
        if (!datos.Disponible) return;
        for (var i = 0; i < 60; i++) dux.Items.Add(ServidorDuxFalso.Item($"C{i:D2}", 100, 1));
        await Conectar();
        for (var i = 0; i < 60; i++) dux.Poner(ServidorDuxFalso.Item($"C{i:D2}", 100, 50));
        dux.Fallar(p => p.Ruta == "v2/items" && p.Offset == 50, _ => ServidorDuxFalso.Error(HttpStatusCode.InternalServerError, "ERROR", "Se cayó"));
        var ultima = await Sincronizar();
        Assert.Equal("Fallida", ultima.GetProperty("estado").GetString());
        Assert.Contains("Se cayó", ultima.GetProperty("error").GetString());
        Assert.All(await Buscar(""), a => Assert.Equal(1m, a.Stock));
    }

    [Fact]
    public async Task Si_faltan_demasiados_articulos_no_aplica_hasta_que_alguien_acepta()
    {
        if (!datos.Disponible) return;
        for (var i = 0; i < 30; i++) dux.Items.Add(ServidorDuxFalso.Item($"D{i:D2}", 100, 1));
        await Conectar();
        dux.Items.RemoveRange(5, 25);
        var ultima = await Sincronizar();
        Assert.Equal(("Fallida", true), (ultima.GetProperty("estado").GetString(), ultima.GetProperty("pideConfirmacion").GetBoolean()));
        Assert.Equal(30, (await Buscar("")).Count);
        Assert.Equal("Exitosa", (await Sincronizar(aceptarFaltantes: true)).GetProperty("estado").GetString());
        Assert.Equal(5, (await Buscar("")).Count);
        // Vacío nunca se acepta.
        dux.Items.Clear();
        Assert.Equal("Fallida", (await Sincronizar(aceptarFaltantes: true)).GetProperty("estado").GetString());
        Assert.Equal(5, (await Buscar("")).Count);
    }

    [Fact]
    public async Task El_token_se_prueba_antes_de_guardar_y_no_vuelve_a_salir()
    {
        if (!datos.Disponible) return;
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/dux/sincronizar", new { aceptarFaltantes = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/dux/token", new { token = "corto" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadGateway, (await admin.PutAsJsonAsync("/api/dux/token", new { token = "un-token-que-dux-no-conoce" })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await admin.GetFromJsonAsync<JsonElement>("/api/dux")).GetProperty("token").ValueKind);

        dux.Items.Add(ServidorDuxFalso.Item("A", 100, 1));
        await Conectar();
        Assert.Equal("abcd", (await admin.GetFromJsonAsync<JsonElement>("/api/dux")).GetProperty("token").GetString());
        foreach (var ruta in new[] { "/api/dux", "/api/dux/estado", "/api/auditoria" })
        {
            var cuerpo = await (await admin.GetAsync(ruta)).Content.ReadAsStringAsync();
            Assert.DoesNotContain(ServidorDuxFalso.TokenDePrueba, cuerpo);
            Assert.DoesNotContain("TokenCifrado", cuerpo);
        }
    }

    [Fact]
    public async Task Cambiar_de_deposito_vuelve_a_leer_el_stock()
    {
        if (!datos.Disponible) return;
        dux.Items.Add(ServidorDuxFalso.Item("A", 100, 8));
        await Conectar(deposito: 1);
        Assert.Equal([("A", null, 8m)], await Buscar(""));
        await Conectar(deposito: 2);
        Assert.Equal([("A", null, 3m)], await Buscar(""));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/dux", new { idDeposito = 77, activa = true, frecuenciaMinutos = 10 })).StatusCode);
    }

    [Fact]
    public async Task La_automatica_respeta_la_frecuencia_y_la_pausa_y_no_corren_dos_a_la_vez()
    {
        if (!datos.Disponible) return;
        dux.Items.Add(ServidorDuxFalso.Item("A", 100, 8));
        Assert.False(await Servicio.Revisar(default));
        await Conectar();
        Assert.False(await Servicio.Revisar(default));

        dux.Demora = TimeSpan.FromSeconds(1);
        Assert.Null(await Servicio.Iniciar("prueba", false, default));
        Assert.Equal("Ya hay una sincronización en curso.", await Servicio.Iniciar("prueba", false, default));
        await Servicio.EnCurso;
    }

    [Fact]
    public async Task Cada_perfil_ve_productos_pero_solo_el_encargado_sincroniza_y_solo_el_administrador_configura()
    {
        if (!datos.Disponible) return;
        async Task<HttpClient> Persona(string perfil)
        {
            await admin.PostAsJsonAsync("/api/usuarios", new { nombre = perfil, nombreUsuario = perfil, password = ApiPrueba.PasswordInicial, perfil, activo = true });
            return await api.Sesion(perfil);
        }
        var armador = await Persona("armador");
        var encargado = await Persona("encargado");
        Assert.Equal(HttpStatusCode.OK, (await armador.GetAsync("/api/productos")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await armador.GetAsync("/api/dux/estado")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PostAsJsonAsync("/api/dux/sincronizar", new { aceptarFaltantes = false })).StatusCode);
        // 409 = tiene permiso, pero todavía no hay token.
        Assert.Equal(HttpStatusCode.Conflict, (await encargado.PostAsJsonAsync("/api/dux/sincronizar", new { aceptarFaltantes = false })).StatusCode);
        foreach (var ruta in new[] { "/api/dux", "/api/dux/depositos" })
            Assert.Equal(HttpStatusCode.Forbidden, (await encargado.GetAsync(ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await encargado.PutAsJsonAsync("/api/dux/token", new { token = ServidorDuxFalso.TokenDePrueba })).StatusCode);
    }

    [Fact]
    public async Task Sin_codigo_de_barras_se_filtra_y_se_cuentan_los_que_tienen_stock()
    {
        if (!datos.Disponible) return;
        dux.Items.Add(ServidorDuxFalso.Item("CON-B", 100, 3, "Con barras", codigosBarra: ["7792222222222"]));
        dux.Items.Add(ServidorDuxFalso.Item("SIN-B", 100, 2, "Sin barras"));
        dux.Items.Add(ServidorDuxFalso.Item("SIN-0", 100, 0, "Sin barras ni stock"));
        await Conectar();
        var todos = await admin.GetFromJsonAsync<JsonElement>("/api/productos?conStock=false&sinBarras=true");
        Assert.Equal(["SIN-B", "SIN-0"], todos.GetProperty("articulos").EnumerateArray().Select(a => a.GetProperty("codigo").GetString()).Order().Reverse());
        Assert.Equal(1, todos.GetProperty("sinBarrasConStock").GetInt32());
        Assert.Equal([("SIN-B", null, 2m)], await Buscar("conStock=true&sinBarras=true"));
        // El código de Dux se sigue pudiendo buscar, aunque no se muestre.
        Assert.Equal([("CON-B", null, 3m)], await Buscar("buscar=CON-B"));
    }

    [Fact]
    public void El_nombre_visible_no_lleva_el_codigo_de_Dux_y_si_el_codigo_de_barras_mas_chico()
    {
        var a = new Articulo { Codigo = "JO002", Nombre = "Zapatilla Joma", Talle = "42", Color = "Blanco", CodigosBarra = ["7790000000017", "12345", "99999"] };
        Assert.Equal("Zapatilla Joma 42 Blanco · 12345", a.Visible());
        Assert.Equal("Grip", new Articulo { Codigo = "GR-1", Nombre = "Grip" }.Visible());
    }
}
