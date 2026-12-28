using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Api.Features.Pedidos;
using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests.TiendaNube;

/// <summary>Lo que se esperó por el límite de pedidos, sin esperar de verdad.</summary>
internal sealed class EsperaSinDemora : EsperaTiendaNube
{
    public List<TimeSpan> Esperas { get; } = [];
    public override Task Esperar(TimeSpan cuanto, CancellationToken ct) { lock (Esperas) Esperas.Add(cuanto); return Task.CompletedTask; }
}

/// <summary>Pedidos de Tienda Nube contra una base propia por prueba y una Tienda Nube falsa.</summary>
public sealed class TiendaNubeTests : IAsyncLifetime
{
    private const string Provisoria = "Provisoria-123";
    private static readonly Guid Sector = Guid.Parse("00000000-0000-0000-0000-00000000b001");
    private static readonly DateTimeOffset Ayer = DateTimeOffset.UtcNow.AddDays(-1);

    private readonly BasePrueba datos = new();
    private readonly ServidorTiendaNubeFalso tn = new();
    private readonly EsperaSinDemora espera = new();
    private ApiPrueba api = null!;
    private HttpClient admin = null!;
    private Dictionary<string, Guid> lugares = [];
    private readonly Dictionary<string, Guid> articulos = [];

    public async Task InitializeAsync()
    {
        await datos.InitializeAsync();
        if (!datos.Disponible) return;
        api = new ApiPrueba(datos.Conexion, servicios: s =>
        {
            s.AddHttpClient<ClienteTiendaNube>().ConfigurePrimaryHttpMessageHandler(() => tn);
            s.RemoveAll<EsperaTiendaNube>();
            s.AddSingleton<EsperaTiendaNube>(espera);
        });
        admin = await api.Sesion("admin");
        var version = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("version").GetInt32();
        var plano = new
        {
            version, confirmarReimpresion = true,
            plano = new { nombre = "Depósito", ancho = 20, largo = 12, alto = 4, croquisEscala = 0.02, croquisX = 0, croquisY = 0, croquisOpacidad = 0.5 },
            sectores = new[] { new { id = Sector, nombre = "Calzado", color = "#2e7d32", x = 5, y = 5, ancho = 6, largo = 4, rotacion = 0 } },
            estanterias = new[]
            {
                new { id = Guid.NewGuid(), pasillo = 1, numero = 1, x = 3.5, y = 2, rotacion = 0, ancho = 1.7, alto = 1.8, profundidad = 0.6, niveles = 4, posicionesPorNivel = 1, sectorId = Sector },
            },
            zonas = new[] { new { id = Guid.NewGuid(), tipo = "Recepcion", nombre = "Recepción", codigo = "RECEPCION", x = 15, y = 9, ancho = 2, largo = 2, rotacion = 0 } },
        };
        var r = await admin.PutAsJsonAsync("/api/deposito", plano);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        lugares = (await admin.GetFromJsonAsync<JsonElement[]>("/api/deposito/ubicaciones"))!.ToDictionary(u => u.GetProperty("codigo").GetString()!, u => u.GetProperty("id").GetGuid());

        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (clave, codigo, talle, color, barras, stock, detalle, noSeGuarda) in new (string, string, string?, string?, string, decimal?, long?, bool)[]
                 {
                     ("JO002-41.5", "JO002", "41.5", "Blanco", "7790000004150", 4, 1, false), ("JO002-42", "JO002", "42", "Blanco", "7790000004200", 4, 2, false),
                     ("JO002-45", "JO002", "45", "Blanco", "7790000004500", 2, 3, false),
                     ("ULTRA102-Choco", "ULTRA102", null, "Chocolate", "7790000010201", 12, 4, false), ("ULTRA102-Vaini", "ULTRA102", null, "Vainilla", "7790000010202", 8, 5, false),
                     ("BP1027", "BP1027", null, null, "7790000102700", 3, null, false), ("BP1028", "BP1028", null, null, "7790000102800", 5, null, false),
                     ("PEL-3", "PEL-3", null, null, "7790000000003", -2, null, false), ("CESPED", "CESPED", null, null, "7790000009999", 25.5m, null, false),
                     ("ENVIO", "ENVIO", null, null, "ENVIO-1", 0, null, true),
                 })
        {
            var a = new Articulo { Codigo = codigo, IdDetalle = detalle, Nombre = $"Artículo {codigo}", Talle = talle, Color = color, CodigosBarra = [barras], Stock = stock,
                Busqueda = codigo.ToLowerInvariant(), NoSeGuarda = noSeGuarda };
            db.Articulos.Add(a);
            articulos[clave] = a.Id;
        }
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (!datos.Disponible) return;
        await api.DisposeAsync();
        await datos.DisposeAsync();
    }

    // ——— Ayudas ———

    private static async Task<JsonElement> Cuerpo(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<T> EnBase<T>(Func<AppDbContext, Task<T>> consulta)
    {
        await using var alcance = api.Services.CreateAsyncScope();
        return await consulta(alcance.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<HttpClient> Persona(string usuario, string perfil)
    {
        var r = await admin.PostAsJsonAsync("/api/usuarios", new { nombre = usuario, nombreUsuario = usuario, password = Provisoria, perfil, activo = true, ajustes = new { } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return await api.Sesion(usuario, Provisoria);
    }

    /// <summary>El administrador en un cliente que no sigue las redirecciones, para ver adónde vuelve el callback.</summary>
    private async Task<HttpClient> AdminSinRedireccion()
    {
        var c = api.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await ApiPrueba.Entrar(c, "admin", ApiPrueba.PasswordPropia)).EnsureSuccessStatusCode();
        return c;
    }

    private static string Estado(string url) => Uri.UnescapeDataString(new Uri(url).Query.TrimStart('?').Split('&').Single(p => p.StartsWith("state=")).Split('=')[1]);

    private async Task<string> PedirAutorizacion(HttpClient c)
    {
        var r = await c.PostAsync("/api/tiendanube/conectar", null);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Cuerpo(r)).GetProperty("url").GetString()!;
    }

    private static async Task<string> Volver(HttpClient c, string? code, string? state)
    {
        var r = await c.GetAsync($"/api/tiendanube/callback?code={code}&state={Uri.EscapeDataString(state ?? "")}");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return r.Headers.Location!.ToString();
    }

    private async Task Conectar()
    {
        (await admin.PutAsJsonAsync("/api/tiendanube/aplicacion", new { idAplicacion = ServidorTiendaNubeFalso.IdAplicacion, secreto = ServidorTiendaNubeFalso.SecretoDePrueba }))
            .EnsureSuccessStatusCode();
        var c = await AdminSinRedireccion();
        tn.Codigos.Add("codigo-bueno");
        Assert.Equal("/tienda-nube?conectada=1", await Volver(c, "codigo-bueno", Estado(await PedirAutorizacion(c))));
    }

    private async Task Activar()
    {
        await Conectar();
        (await admin.PostAsync("/api/tiendanube/diagnostico", null)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/tiendanube/activa", new { activa = true })).EnsureSuccessStatusCode();
    }

    private Task<ResumenLectura?> Leer() => api.Services.GetRequiredService<ServicioTiendaNube>().Ciclo(forzarRevision: true, CancellationToken.None);

    private async Task<JsonElement> PedidoPorNumero(HttpClient c, long numero)
    {
        var lista = await c.GetFromJsonAsync<JsonElement>("/api/pedidos");
        var id = lista.GetProperty("pedidos").EnumerateArray().Single(p => p.GetProperty("numero").GetInt64() == numero).GetProperty("id").GetGuid();
        return await c.GetFromJsonAsync<JsonElement>($"/api/pedidos/{id}");
    }

    private async Task Guardar(string ubicacion, string articulo, decimal cantidad)
    {
        var r = await admin.PostAsJsonAsync("/api/stock/movimientos", new { articuloId = articulos[articulo], cantidad, haciaId = lugares[ubicacion] });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    private Task<HttpResponseMessage> Retirar(HttpClient c, Guid pedido, string ubicacion, string codigo, decimal cantidad = 1, Guid? idLectura = null) =>
        c.PostAsJsonAsync($"/api/pedidos/{pedido}/retiros", new { ubicacionId = lugares[ubicacion], codigo, cantidad, idLectura });

    private static async Task<string?> Motivo(HttpResponseMessage r) =>
        (await Cuerpo(r)).TryGetProperty("motivo", out var m) ? m.GetString() : null;

    private JsonObject PedidoSimple(long id, DateTimeOffset modificado, string envio = "unpacked", string estado = "open", params JsonObject[] productos) =>
        tn.Pedido(id, modificado, envio: envio, estado: estado, productos: productos.Length > 0 ? productos
            : [ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla Joma", 1, variante: 5001, valores: ["41,5", "Blanco"]),
               ServidorTiendaNubeFalso.Producto(2, "BP1027", "Paleta", 1, variante: 5002)]);

    // ——— Conexión ———

    [Fact]
    public async Task Conecta_con_un_state_de_un_solo_uso_atado_a_la_sesion_y_no_muestra_secretos()
    {
        if (!datos.Disponible) return;
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/tiendanube/aplicacion", new { idAplicacion = "abc", secreto = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/api/tiendanube/conectar", null)).StatusCode);
        (await admin.PutAsJsonAsync("/api/tiendanube/aplicacion", new { idAplicacion = ServidorTiendaNubeFalso.IdAplicacion, secreto = ServidorTiendaNubeFalso.SecretoDePrueba }))
            .EnsureSuccessStatusCode();
        var armador = await Persona("armador1", "armador");
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.GetAsync("/api/tiendanube")).StatusCode);

        var c = await AdminSinRedireccion();
        var url = await PedirAutorizacion(c);
        Assert.StartsWith($"https://www.tiendanube.com/apps/{ServidorTiendaNubeFalso.IdAplicacion}/authorize?state=", url);
        var estado = Estado(url);
        tn.Codigos.UnionWith(["c1", "c2", "c3"]);

        // Otro state, ninguno, o el bueno desde otro navegador (sin la cookie) no sirven.
        Assert.Equal("/tienda-nube?error=estado", await Volver(c, "c1", "inventado"));
        Assert.Equal("/tienda-nube?error=estado", await Volver(c, "c1", null));
        Assert.Equal("/tienda-nube?error=estado", await Volver(await AdminSinRedireccion(), "c1", estado));
        // Sin sesión de administrador, tampoco.
        var anonimo = api.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal("/tienda-nube?error=sesion", await Volver(anonimo, "c1", estado));

        // Un state nuevo reemplaza la cookie del navegador: vuelve con el último.
        estado = Estado(await PedirAutorizacion(c));
        Assert.Equal("/tienda-nube?conectada=1", await Volver(c, "c2", estado));
        // De un solo uso.
        Assert.Equal("/tienda-nube?error=estado", await Volver(c, "c3", estado));

        // Vencido.
        var vencido = Estado(await PedirAutorizacion(c));
        await EnBase(db => db.EstadosAutorizacion.Where(e => e.UsadoEn == null).ExecuteUpdateAsync(s => s.SetProperty(e => e.VenceEn, DateTimeOffset.UtcNow.AddMinutes(-1))));
        Assert.Equal("/tienda-nube?error=estado", await Volver(c, "c3", vencido));

        var vista = await admin.GetStringAsync("/api/tiendanube");
        Assert.DoesNotContain(ServidorTiendaNubeFalso.TokenDePrueba, vista);
        Assert.DoesNotContain(ServidorTiendaNubeFalso.SecretoDePrueba, vista);
        var v = JsonDocument.Parse(vista).RootElement;
        Assert.Equal(ServidorTiendaNubeFalso.TokenDePrueba[^4..], v.GetProperty("token").GetString());
        Assert.Equal(ServidorTiendaNubeFalso.SecretoDePrueba[^4..], v.GetProperty("secreto").GetString());
        Assert.Equal(ServidorTiendaNubeFalso.Tienda, v.GetProperty("idTienda").GetInt64());
        Assert.EndsWith("/api/tiendanube/callback", v.GetProperty("direcciones").GetProperty("callback").GetString());

        var (conexion, auditoria) = await EnBase(async db => (await db.ConexionesTiendaNube.AsNoTracking().SingleAsync(),
            string.Join("\n", await db.RegistrosAuditoria.Select(r => r.DetalleJson).ToListAsync())));
        Assert.NotEqual(ServidorTiendaNubeFalso.TokenDePrueba, conexion.TokenCifrado);
        Assert.DoesNotContain(ServidorTiendaNubeFalso.SecretoDePrueba, conexion.SecretoCifrado);
        Assert.DoesNotContain(ServidorTiendaNubeFalso.TokenDePrueba, auditoria);
        Assert.DoesNotContain(ServidorTiendaNubeFalso.SecretoDePrueba, auditoria);
        Assert.Contains("IdAplicacion", auditoria);
    }

    [Fact]
    public async Task Sin_permiso_de_lectura_de_pedidos_no_se_conecta()
    {
        if (!datos.Disponible) return;
        (await admin.PutAsJsonAsync("/api/tiendanube/aplicacion", new { idAplicacion = ServidorTiendaNubeFalso.IdAplicacion, secreto = ServidorTiendaNubeFalso.SecretoDePrueba }))
            .EnsureSuccessStatusCode();
        tn.Alcances = "read_products";
        tn.Codigos.Add("c");
        var c = await AdminSinRedireccion();
        Assert.Equal("/tienda-nube?error=alcances", await Volver(c, "c", Estado(await PedirAutorizacion(c))));
        tn.Alcances = "write_orders,read_products";
        tn.Codigos.Add("d");
        Assert.Equal("/tienda-nube?conectada=1", await Volver(c, "d", Estado(await PedirAutorizacion(c))));
    }

    // ——— Diagnóstico y lectura ———

    [Fact]
    public async Task El_diagnostico_empareja_sin_guardar_pedidos_y_hace_falta_para_activar()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        tn.Pedido(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla Joma", 1, variante: 5003), ServidorTiendaNubeFalso.Producto(2, "KIT1", "Kit", 1, kit: true)]);
        tn.Pedido(1003, Ayer, envio: "unshipped", retiro: true, productos:
            [ServidorTiendaNubeFalso.Producto(1, "ULTRA102", "Grip", 2, valores: ["VAINILLA"]), ServidorTiendaNubeFalso.Producto(2, "ENVIO", "Envío", 1)]);
        tn.Pedido(1004, Ayer, pago: "pending", productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1)]);
        tn.Pedido(1005, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "bp1028", "Paleta en minúsculas", 1)]);
        await Conectar();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync("/api/tiendanube/activa", new { activa = true })).StatusCode);

        var r = await admin.PostAsync("/api/tiendanube/diagnostico", null);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var d = await Cuerpo(r);
        Assert.Equal(4, d.GetProperty("pedidos").GetInt32());
        Assert.Equal(7, d.GetProperty("lineas").GetInt32());
        Assert.Equal(3, d.GetProperty("porCodigo").GetInt32()); // BP1027, ENVIO y bp1028
        Assert.Equal(2, d.GetProperty("porVariante").GetInt32()); // JO002 41,5 y ULTRA102 Vainilla
        Assert.Equal(1, d.GetProperty("noSeGuardan").GetInt32());
        var sin = Assert.Single(d.GetProperty("sinEmparejar").EnumerateArray());
        Assert.Equal("JO002", sin.GetProperty("sku").GetString());
        Assert.Equal("KIT1", Assert.Single(d.GetProperty("kits").EnumerateArray()).GetProperty("sku").GetString());
        Assert.Equal((3, 1, 3, 1, 1), (d.GetProperty("listos").GetInt32(), d.GetProperty("conProblemas").GetInt32(), d.GetProperty("envio").GetInt32(),
            d.GetProperty("retiro").GetInt32(), d.GetProperty("yaEmbalados").GetInt32()));
        Assert.DoesNotContain("Ana", d.ToString());
        Assert.Equal(0, await EnBase(db => db.Pedidos.CountAsync()));
        // El token va en Authorization: Bearer y cada pedido lleva User-Agent.
        Assert.All(tn.Recibidos, p => Assert.False(string.IsNullOrEmpty(p.UserAgent)));
        Assert.Contains(tn.Recibidos, p => p.Ruta.EndsWith("/orders") && p.Token == $"Bearer {ServidorTiendaNubeFalso.TokenDePrueba}" && p.Consulta["per_page"] == "200");

        Assert.True((await admin.PutAsJsonAsync("/api/tiendanube/activa", new { activa = true })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task La_carga_inicial_deja_afuera_lo_embalado_y_la_revision_lee_lo_modificado()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        PedidoSimple(1002, Ayer, envio: "unshipped");
        PedidoSimple(1003, Ayer, envio: "shipped");
        await Activar();
        var inicial = await Leer();
        Assert.True(inicial!.CargaInicial);
        Assert.Equal(1, inicial.Nuevos);
        var pedidos = await EnBase(db => db.Pedidos.Include(p => p.Lineas).AsNoTracking().ToListAsync());
        var p = Assert.Single(pedidos);
        Assert.Equal((1L, "Ana Compradora", EstadoPedido.PorPreparar), (p.Numero, p.Comprador, p.Estado));
        Assert.All(p.Lineas, l => Assert.Equal(EstadoLinea.Emparejada, l.Estado));
        Assert.Equal(articulos["JO002-41.5"], p.Lineas.Single(l => l.Sku == "JO002").ArticuloId);

        // Cambió la cantidad, y entró uno nuevo pagado después de la carga inicial que ya se embaló en Tienda Nube: embalado
        // no es despachado, así que entra por preparar, como cualquier otro.
        tn.Pedidos[1001]["products"]![0]!["quantity"] = 2;
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        tn.Pedido(1004, DateTimeOffset.UtcNow.AddHours(2), envio: "unshipped", productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1)]);
        var segunda = await Leer();
        Assert.False(segunda!.CargaInicial);
        Assert.Equal((1, 1), (segunda.Nuevos, segunda.Actualizados));
        Assert.Contains(tn.Recibidos, x => x.Consulta.ContainsKey("updated_at_min"));
        pedidos = await EnBase(db => db.Pedidos.Include(x => x.Lineas).AsNoTracking().OrderBy(x => x.Numero).ToListAsync());
        Assert.Equal(2, pedidos[0].Lineas.Single(l => l.Sku == "JO002").Cantidad);
        Assert.Equal((false, EstadoPedido.PorPreparar, "unshipped"), (pedidos[1].SalioSinRegistrar, pedidos[1].Estado, pedidos[1].EnvioTienda));
        Assert.Equal(2, pedidos.Count);
    }

    // ——— Webhooks ———

    private async Task<HttpResponseMessage> Webhook(string ruta, string json, string? secreto = ServidorTiendaNubeFalso.SecretoDePrueba)
    {
        var cuerpo = Encoding.UTF8.GetBytes(json);
        var pedido = new HttpRequestMessage(HttpMethod.Post, ruta) { Content = new ByteArrayContent(cuerpo) };
        pedido.Content.Headers.ContentType = new("application/json");
        if (secreto is not null) pedido.Headers.Add(FirmaTiendaNube.Encabezado, FirmaTiendaNube.Calcular(cuerpo, secreto));
        return await api.CreateClient().SendAsync(pedido);
    }

    [Fact]
    public async Task Los_webhooks_firmados_son_solo_un_aviso_aunque_lleguen_repetidos_o_desordenados()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        await Activar();
        await Leer();
        const string aviso = """{"store_id":4242,"event":"order/updated","id":1001}""";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook("/api/tiendanube/webhooks", aviso, secreto: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook("/api/tiendanube/webhooks", aviso, secreto: "otro")).StatusCode);
        Assert.Equal(0, await EnBase(db => db.AvisosTiendaNube.CountAsync()));

        // Se cancela en Tienda Nube; llega primero el aviso viejo de «pagado» y dos veces el de «cancelado».
        tn.Pedidos[1001]["status"] = "cancelled";
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        foreach (var evento in new[] { "order/cancelled", "order/paid", "order/cancelled" })
            Assert.Equal(HttpStatusCode.OK, (await Webhook("/api/tiendanube/webhooks", $$"""{"store_id":4242,"event":"{{evento}}","id":1001}""")).StatusCode);
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(3));
        await api.Services.GetRequiredService<ServicioTiendaNube>().Ciclo(forzarRevision: false, CancellationToken.None);
        var p = await EnBase(db => db.Pedidos.AsNoTracking().SingleAsync());
        Assert.True(p.Cancelado);
        Assert.Equal(3, await EnBase(db => db.AvisosTiendaNube.CountAsync(a => a.ProcesadoEn != null)));
        // Cancelado sin nada retirado: no aparece en la lista.
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>("/api/pedidos")).GetProperty("pedidos").EnumerateArray());
    }

    [Fact]
    public async Task Los_webhooks_de_privacidad_borran_el_nombre_y_no_guardan_datos_del_cliente()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        PedidoSimple(1002, Ayer);
        await Activar();
        await Leer();
        const string cliente = """{"store_id":4242,"customer":{"id":55,"email":"ana@ejemplo.com","phone":"+54 11 5555-0000","identification":"20123456789"},"orders_to_redact":[1001]}""";
        Assert.Equal(HttpStatusCode.OK, (await Webhook("/api/tiendanube/privacidad/clientes", cliente)).StatusCode);
        const string pedidoDeDatos = """{"store_id":4242,"customer":{"id":55,"email":"ana@ejemplo.com"},"orders_requested":[1002],"data_request":{"id":9}}""";
        Assert.Equal(HttpStatusCode.OK, (await Webhook("/api/tiendanube/privacidad/datos", pedidoDeDatos)).StatusCode);
        await api.Services.GetRequiredService<ServicioTiendaNube>().Ciclo(forzarRevision: false, CancellationToken.None);
        var pedidos = await EnBase(db => db.Pedidos.AsNoTracking().OrderBy(p => p.Numero).ToListAsync());
        Assert.Null(pedidos[0].Comprador);
        Assert.Equal("Ana Compradora", pedidos[1].Comprador);
        var avisos = await EnBase(db => db.AvisosTiendaNube.AsNoTracking().ToListAsync());
        Assert.DoesNotContain(avisos, a => (a.PedidosJson ?? "").Contains('@') || (a.Error ?? "").Contains('@'));
        Assert.Contains(avisos, a => a.Evento == "customers/data_request" && a.PedidosJson == "[1002]");

        Assert.Equal(HttpStatusCode.OK, (await Webhook("/api/tiendanube/privacidad/tienda", """{"store_id":4242}""")).StatusCode);
        await api.Services.GetRequiredService<ServicioTiendaNube>().Ciclo(forzarRevision: false, CancellationToken.None);
        Assert.All(await EnBase(db => db.Pedidos.AsNoTracking().ToListAsync()), p => Assert.Null(p.Comprador));
        var conexion = await EnBase(db => db.ConexionesTiendaNube.AsNoTracking().SingleAsync());
        Assert.Equal((null, false), (conexion.TokenCifrado, conexion.Activa));
    }

    // ——— Armar, controlar y despachar ———

    [Fact]
    public async Task Arma_uno_por_vez_frena_lo_que_no_coincide_y_controla_otra_persona()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "JO002-41.5", 3);
        await Guardar("P01-E01-N02", "BP1027", 1);
        await Guardar("P01-E01-N03", "PEL-3", 5);
        var armador = await Persona("armador1", "armador");
        var otro = await Persona("armador2", "armador");
        var embalador = await Persona("embalador1", "embalador");

        var pedido = await PedidoPorNumero(armador, 1);
        var id = pedido.GetProperty("id").GetGuid();
        var jo = pedido.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("sku").GetString() == "JO002");
        Assert.Equal("P01-E01-N01", Assert.Single(jo.GetProperty("ubicaciones").EnumerateArray()).GetProperty("ubicacion").GetProperty("codigo").GetString());

        Assert.Equal("sinTomar", await Motivo(await Retirar(armador, id, "P01-E01-N01", "7790000004150")));
        Assert.True((await armador.PostAsync($"/api/pedidos/{id}/tomar", null)).IsSuccessStatusCode);
        var tomado = await otro.PostAsync($"/api/pedidos/{id}/tomar", null);
        Assert.Equal(HttpStatusCode.Conflict, tomado.StatusCode);
        Assert.Equal("tomado", await Motivo(tomado));

        Assert.Equal("noCoincide", await Motivo(await Retirar(armador, id, "P01-E01-N03", "7790000000003")));
        var lectura = Guid.NewGuid();
        var r = await Retirar(armador, id, "P01-E01-N01", "7790000004150", idLectura: lectura);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        // La misma lectura otra vez (se cortó la red): no se cuenta dos veces.
        Assert.True((await Cuerpo(await Retirar(armador, id, "P01-E01-N01", "7790000004150", idLectura: lectura))).GetProperty("repetido").GetBoolean());
        Assert.Equal("noCoincide", await Motivo(await Retirar(armador, id, "P01-E01-N01", "7790000004150")));
        var fin = await Cuerpo(await Retirar(armador, id, "P01-E01-N02", "7790000102700"));
        Assert.Equal("Armado", fin.GetProperty("pedido").GetProperty("estado").GetString());
        var movimientos = await EnBase(db => db.Movimientos.AsNoTracking().Where(m => m.LineaPedidoId != null).ToListAsync());
        Assert.Equal(2, movimientos.Count);
        Assert.All(movimientos, m => Assert.Equal((MotivoMovimiento.Retirar, (Guid?)null), (m.Motivo, m.HaciaId)));

        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PostAsJsonAsync($"/api/pedidos/{id}/controles", new { codigo = "7790000004150" })).StatusCode);
        Assert.Equal("noCoincide", await Motivo(await embalador.PostAsJsonAsync($"/api/pedidos/{id}/controles", new { codigo = "7790000000003" })));
        (await embalador.PostAsJsonAsync($"/api/pedidos/{id}/controles", new { codigo = "7790000004150" })).EnsureSuccessStatusCode();
        Assert.Equal("noCoincide", await Motivo(await embalador.PostAsJsonAsync($"/api/pedidos/{id}/controles", new { codigo = "7790000004150" })));
        var bloqueado = await Cuerpo(await embalador.PostAsJsonAsync($"/api/pedidos/{id}/controles", new { codigo = "BP1027" }));
        Assert.Equal("Armado",bloqueado.GetProperty("estado").GetString());
        var version=bloqueado.GetProperty("embalaje").GetProperty("version").GetInt32();
        var resolver=new {accion="resolver",nota="Se retiraron los productos incorrectos",version,idLectura=Guid.NewGuid()};
        Assert.Equal(HttpStatusCode.Forbidden,(await embalador.PostAsJsonAsync($"/api/pedidos/{id}/controles",resolver)).StatusCode);
        (await admin.PostAsJsonAsync($"/api/pedidos/{id}/controles",resolver)).EnsureSuccessStatusCode();
        var controlado=await Cuerpo(await embalador.PostAsJsonAsync($"/api/pedidos/{id}/controles",
            new {accion="finalizar",version=version+1,idLectura=Guid.NewGuid()}));
        Assert.Equal(("Controlado", "embalador1", false), (controlado.GetProperty("estado").GetString(), controlado.GetProperty("controladoPor").GetString(),
            controlado.GetProperty("controloQuienArmo").GetBoolean()));
        var salida = new { accion="salida", transportista="Retiro", pedidos=new[] { new { pedidoId=id,
            version=controlado.GetProperty("despacho").GetProperty("version").GetInt32(),
            codigos=new[]{"#"+controlado.GetProperty("numero").GetInt64()} } } };
        var despachado = await Cuerpo(await embalador.PostAsJsonAsync($"/api/pedidos/{id}/despachar", salida));
        Assert.Equal("cambio",await Motivo(await embalador.PostAsJsonAsync($"/api/pedidos/{id}/despachar", salida)));
        Assert.Equal("Despachado", despachado.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Embalaje_con_dos_bultos_reanuda_y_no_descuenta_stock()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001,Ayer,productos:[ServidorTiendaNubeFalso.Producto(1,"BP1027","Paleta",3)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01","BP1027",4);
        var id=(await PedidoPorNumero(admin,1)).GetProperty("id").GetGuid();
        (await admin.PostAsync($"/api/pedidos/{id}/tomar",null)).EnsureSuccessStatusCode();
        (await Retirar(admin,id,"P01-E01-N01","BP1027",3)).EnsureSuccessStatusCode();
        var movimientos=await EnBase(db=>db.Movimientos.CountAsync());
        var ruta=$"/api/pedidos/{id}/controles";
        async Task<JsonElement> Enviar(object datos)
        {
            var respuesta=await admin.PostAsJsonAsync(ruta,datos);
            Assert.True(respuesta.IsSuccessStatusCode,await respuesta.Content.ReadAsStringAsync());
            return await Cuerpo(respuesta);
        }
        var lectura=new {accion="leer",codigo="BP1027",version=0,idLectura=Guid.NewGuid()};
        await Enviar(lectura);
        var repetido=await Enviar(lectura);
        Assert.Equal(1,repetido.GetProperty("lineas")[0].GetProperty("controlado").GetDecimal());
        Assert.Equal("cambio",await Motivo(await admin.PostAsJsonAsync(ruta,lectura with {idLectura=Guid.NewGuid()})));
        await Enviar(new {accion="pausar",version=1,idLectura=Guid.NewGuid()});
        Assert.Equal("estado",await Motivo(await admin.PostAsJsonAsync(ruta,lectura with {version=2,idLectura=Guid.NewGuid()})));
        await Enviar(new {accion="continuar",version=2,idLectura=Guid.NewGuid()});
        var pedido=await Enviar(new {accion="nuevo",version=3,idLectura=Guid.NewGuid()});
        var bultos=pedido.GetProperty("embalaje").GetProperty("bultos");
        var bulto=bultos[1].GetProperty("codigo").GetString();
        Assert.NotEqual(bulto,bultos[0].GetProperty("codigo").GetString());
        var lineaId=pedido.GetProperty("lineas")[0].GetProperty("id").GetGuid();
        var manual=new {accion="manual",lineaId,cantidad=2,bulto,version=4,idLectura=Guid.NewGuid()};
        var otro=await Persona("embalador2","embalador");
        Assert.Equal(HttpStatusCode.Forbidden,(await otro.PostAsJsonAsync(ruta,manual)).StatusCode);
        await Enviar(manual);
        var final=await Enviar(new {accion="finalizar",version=5,idLectura=Guid.NewGuid()});
        Assert.Equal("Controlado",final.GetProperty("estado").GetString());
        async Task ComprobarAbc(int v,int unidades)
        {
            const string abc="/api/stock/abc";
            (await admin.PostAsJsonAsync(abc+"/calcular",new { version=v,minimo=1 })).EnsureSuccessStatusCode();
            var filas=await admin.GetFromJsonAsync<JsonElement>(abc+"?nivel=SKU&buscar=BP1027");
            Assert.Equal(unidades,filas.GetProperty("lista")[0].GetProperty("unidades").GetDecimal());
        }
        await ComprobarAbc(0,0);
        const string url="/api/pedidos/despachar";
        object Operar(string accion,int revision,string codigo) => new { accion,transportista="Correo", seguimiento="TR1",motivo="Revisión",
            pedidos=new[]{new {pedidoId=id, version=revision, codigos=new[]{codigo}}} };
        var revision=final.GetProperty("despacho").GetProperty("version").GetInt32();
        Assert.Equal("bulto",await Motivo(await admin.PostAsJsonAsync(url,Operar("salida",revision,"OTRO"))));
        var parcial=await Cuerpo(await admin.PostAsJsonAsync(url,Operar("salida",revision++,bulto!)));
        await ComprobarAbc(1,2);
        Assert.True(parcial.GetProperty("despacho").GetProperty("parcial").GetBoolean());
        Assert.Equal("bulto",await Motivo(await admin.PostAsJsonAsync(url,Operar("salida",revision,bulto!))));
        await Cuerpo(await admin.PostAsJsonAsync(url,Operar("incidencia",revision++,"")));
        Assert.Equal("estado",await Motivo(await admin.PostAsJsonAsync(url,Operar("salida",revision,"1"))));
        await Cuerpo(await admin.PostAsJsonAsync(url,Operar("resolver",revision++,"")));
        var completo=await Cuerpo(await admin.PostAsJsonAsync(url,Operar("salida",revision++,"1")));
        Assert.Equal("Despachado",completo.GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Forbidden,(await otro.PostAsJsonAsync(url,Operar("anular",revision,bulto!))).StatusCode);
        var anulado=await Cuerpo(await admin.PostAsJsonAsync(url,Operar("anular",revision,bulto!)));
        await ComprobarAbc(2,1);
        Assert.True(anulado.GetProperty("despacho").GetProperty("parcial").GetBoolean());
        Assert.Equal(2,final.GetProperty("embalaje").GetProperty("bultos")[1].GetProperty("contenido").GetProperty(lineaId.ToString()).GetDecimal());
        Assert.Equal(movimientos,await EnBase(db=>db.Movimientos.CountAsync()));
    }

    [Fact]
    public async Task Quien_armo_no_controla_salvo_el_administrador_y_queda_registrado()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1)]);
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "BP1027", 1);
        await Guardar("P01-E01-N02", "BP1028", 1);
        var encargado = await Persona("encargado1", "encargado");
        var embalador = await Persona("embalador1", "embalador");
        var uno = (await PedidoPorNumero(encargado, 1)).GetProperty("id").GetGuid();
        var dos = (await PedidoPorNumero(encargado, 2)).GetProperty("id").GetGuid();

        // El encargado tiene permiso de controlar, pero no lo que armó él.
        (await encargado.PostAsync($"/api/pedidos/{uno}/tomar", null)).EnsureSuccessStatusCode();
        (await Retirar(encargado, uno, "P01-E01-N01", "BP1027")).EnsureSuccessStatusCode();
        Assert.True((await PedidoPorNumero(encargado, 1)).GetProperty("armadoPorMi").GetBoolean());
        var propio = await encargado.PostAsJsonAsync($"/api/pedidos/{uno}/controles", new { codigo = "BP1027" });
        Assert.Equal(HttpStatusCode.Conflict, propio.StatusCode);
        Assert.Equal("quienArmo", await Motivo(propio));
        Assert.Equal("quienArmo", await Motivo(await encargado.PostAsJsonAsync($"/api/pedidos/{uno}/controles",
            new { accion = "pausar", version = 0, idLectura = Guid.NewGuid() })));
        var otro = await Cuerpo(await embalador.PostAsJsonAsync($"/api/pedidos/{uno}/controles", new { codigo = "BP1027" }));
        Assert.Equal(("Controlado", "embalador1", false), (otro.GetProperty("estado").GetString(), otro.GetProperty("controladoPor").GetString(),
            otro.GetProperty("controloQuienArmo").GetBoolean()));

        // El administrador sí puede, y queda registrado.
        (await admin.PostAsync($"/api/pedidos/{dos}/tomar", null)).EnsureSuccessStatusCode();
        (await Retirar(admin, dos, "P01-E01-N02", "BP1028")).EnsureSuccessStatusCode();
        var c = await Cuerpo(await admin.PostAsJsonAsync($"/api/pedidos/{dos}/controles", new { codigo = "BP1028" }));
        Assert.Equal("Controlado", c.GetProperty("estado").GetString());
        Assert.True(c.GetProperty("controloQuienArmo").GetBoolean());

        var zonaId = await EnBase(async db => {
            var zona = new Zona { Codigo="SAL", Nombre="Salida", Tipo=TipoZona.Piso, Ancho=1, Largo=1 };
            db.Zonas.Add(zona);
            await db.SaveChangesAsync();
            return zona.Id;
        });
        var primero = new { pedidoId=uno, version=otro.GetProperty("despacho").GetProperty("version").GetInt32(), codigos=new[]{"1"} };
        var segundo = new { pedidoId=dos, version=c.GetProperty("despacho").GetProperty("version").GetInt32(), codigos=new[]{"2"} };
        var asignado = await Cuerpo(await admin.PostAsJsonAsync("/api/pedidos/despachar",new { accion="zona",zonaId,pedidos=new[]{primero} }));
        Assert.Equal("SAL",asignado.GetProperty("despacho").GetProperty("zona").GetProperty("codigo").GetString());
        primero = primero with {version=primero.version+1};
        var lote = new { accion="salida", transportista="Correo", pedidos=new[]{primero,segundo} };
        var invalido = lote with {pedidos=new[]{primero,segundo with {codigos=new[]{"OTRO"}}}};
        Assert.Equal("bulto",await Motivo(await admin.PostAsJsonAsync("/api/pedidos/despachar",invalido)));
        Assert.Equal(0,await EnBase(db=>db.Pedidos.CountAsync(p=>p.Estado==EstadoPedido.Despachado)));
        (await admin.PostAsJsonAsync("/api/pedidos/despachar",lote)).EnsureSuccessStatusCode();
        Assert.Equal(2,await EnBase(db=>db.Pedidos.CountAsync(p=>p.Estado==EstadoPedido.Despachado)));
        var registro = Assert.Single(await EnBase(db => db.RegistrosAuditoria.AsNoTracking().Where(r => r.Accion == "Controló lo que armó").ToListAsync()));
        Assert.Equal((dos.ToString(), "admin"), (registro.EntidadId, registro.Usuario));
    }

    // ——— Pedidos trabados ———

    [Fact]
    public async Task Se_destraba_con_no_sale_del_deposito_no_se_guarda_y_cambios_en_Tienda_Nube_y_conserva_quien_armo()
    {
        if (!datos.Disponible) return;
        JsonObject Jo(long id) => ServidorTiendaNubeFalso.Producto(id, "JO002", "Zapatilla Joma", 1, variante: 5001, valores: ["41,5", "Blanco"]);
        PedidoSimple(1001, Ayer, productos: [Jo(1), ServidorTiendaNubeFalso.Producto(2, "BP1027", "Paleta", 1)]);
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1), ServidorTiendaNubeFalso.Producto(2, "CESPED", "Colocación", 1)]);
        PedidoSimple(1003, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1), ServidorTiendaNubeFalso.Producto(2, "PEL-3", "Flete", 1)]);
        PedidoSimple(1004, Ayer, productos: [Jo(1), ServidorTiendaNubeFalso.Producto(2, "BP1028", "Paleta", 1)]);
        PedidoSimple(1005, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "CESPED", "Colocación", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "JO002-41.5", 2);
        await Guardar("P01-E01-N02", "BP1028", 2);
        var armador = await Persona("armador1", "armador");
        var encargado = await Persona("encargado1", "encargado");
        async Task<Guid> ArmarUno(int numero, string ubicacion, string codigo)
        {
            var id = (await PedidoPorNumero(armador, numero)).GetProperty("id").GetGuid();
            (await armador.PostAsync($"/api/pedidos/{id}/tomar", null)).EnsureSuccessStatusCode();
            var r = await Cuerpo(await Retirar(armador, id, ubicacion, codigo));
            Assert.Equal("Armando", r.GetProperty("pedido").GetProperty("estado").GetString());
            return id;
        }
        async Task Armado(int numero)
        {
            var p = await PedidoPorNumero(encargado, numero);
            Assert.Equal(("Armado", "armador1", false), (p.GetProperty("estado").GetString(), p.GetProperty("armadoPor").GetString(),
                p.GetProperty("nadaParaPreparar").GetBoolean()));
        }

        // «No sale del depósito» en lo único que faltaba.
        var uno = await ArmarUno(1, "P01-E01-N01", "7790000004150");
        var linea = (await PedidoPorNumero(encargado, 1)).GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("sku").GetString() == "BP1027");
        (await encargado.PutAsJsonAsync($"/api/pedidos/{uno}/lineas/{linea.GetProperty("id").GetGuid()}/articulo", new { noSeArma = true })).EnsureSuccessStatusCode();
        await Armado(1);

        // «No se guarda en el depósito», de a uno (la ficha del artículo)…
        await ArmarUno(2, "P01-E01-N02", "7790000102800");
        (await encargado.PutAsJsonAsync($"/api/stock/articulos/{articulos["CESPED"]}/configuracion", new { noSeGuarda = true })).EnsureSuccessStatusCode();
        await Armado(2);
        // …y de a varios.
        await ArmarUno(3, "P01-E01-N02", "7790000102800");
        (await encargado.PutAsJsonAsync("/api/stock/articulos/no-se-guarda", new { ids = new[] { articulos["PEL-3"] }, noSeGuarda = true })).EnsureSuccessStatusCode();
        await Armado(3);

        // En Tienda Nube sacaron del pedido lo que faltaba.
        await ArmarUno(4, "P01-E01-N01", "7790000004150");
        tn.Pedidos[1004]["products"] = new JsonArray(Jo(1));
        tn.Pedidos[1004]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        await Leer();
        await Armado(4);

        // Nunca hubo nada para sacar: no pasa solo a Armado.
        var cinco = await PedidoPorNumero(encargado, 5);
        Assert.Equal(("PorPreparar", true), (cinco.GetProperty("estado").GetString(), cinco.GetProperty("nadaParaPreparar").GetBoolean()));

        var registros = await EnBase(db => db.RegistrosAuditoria.AsNoTracking().Where(r => r.Accion == "Armado sin más retiros").OrderBy(r => r.Id).ToListAsync());
        Assert.Equal(["encargado1", "encargado1", "encargado1", "Tienda Nube"], registros.Select(r => r.Usuario));
        Assert.All(registros, r => Assert.Contains("armador1", r.DetalleJson));
        Assert.Equal(4, await EnBase(db => db.Movimientos.CountAsync(m => m.LineaPedidoId != null)));
    }

    [Fact]
    public async Task Un_producto_real_con_ENVIO_se_arma_y_controla_y_solo_ENVIO_lo_cierra_una_persona()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1), ServidorTiendaNubeFalso.Producto(2, "ENVIO", "Envío", 1)]);
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "ENVIO", "Envío", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "BP1027", 1);
        var armador = await Persona("armador1", "armador");
        var encargado = await Persona("encargado1", "encargado");
        var embalador = await Persona("embalador1", "embalador");

        var uno = await PedidoPorNumero(encargado, 1);
        var idUno = uno.GetProperty("id").GetGuid();
        Assert.False(uno.GetProperty("nadaParaPreparar").GetBoolean());
        Assert.Equal("estado", await Motivo(await encargado.PostAsync($"/api/pedidos/{idUno}/cerrar", null)));
        (await armador.PostAsync($"/api/pedidos/{idUno}/tomar", null)).EnsureSuccessStatusCode();
        var armado = await Cuerpo(await Retirar(armador, idUno, "P01-E01-N01", "7790000102700"));
        Assert.Equal("Armado", armado.GetProperty("pedido").GetProperty("estado").GetString());
        var controlado = await Cuerpo(await embalador.PostAsJsonAsync($"/api/pedidos/{idUno}/controles", new { codigo = "7790000102700" }));
        Assert.Equal("Controlado", controlado.GetProperty("estado").GetString());

        var lista = await encargado.GetFromJsonAsync<JsonElement>("/api/pedidos");
        var fila = lista.GetProperty("pedidos").EnumerateArray().Single(p => p.GetProperty("numero").GetInt64() == 2);
        Assert.Equal(("PorPreparar", true), (fila.GetProperty("estado").GetString(), fila.GetProperty("nadaParaPreparar").GetBoolean()));
        var idDos = fila.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PostAsync($"/api/pedidos/{idDos}/cerrar", null)).StatusCode);
        var cerrado = await Cuerpo(await encargado.PostAsync($"/api/pedidos/{idDos}/cerrar", null));
        Assert.Equal(("Despachado", "encargado1"), (cerrado.GetProperty("estado").GetString(), cerrado.GetProperty("despachadoPor").GetString()));
        Assert.Equal("estado", await Motivo(await encargado.PostAsync($"/api/pedidos/{idDos}/cerrar", null)));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == "Cerrado sin preparar" && r.Usuario == "encargado1")));
        Assert.Equal(1, await EnBase(db => db.Movimientos.CountAsync(m => m.LineaPedidoId != null)));
    }

    // ——— Códigos compartidos en el embalaje ———

    [Fact]
    public async Task Un_codigo_de_varias_variantes_lo_elige_quien_embala_sin_incidencia()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, productos: [
            ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla Joma", 1, variante: 5001, valores: ["41,5", "Blanco"]),
            ServidorTiendaNubeFalso.Producto(2, "JO002", "Zapatilla Joma", 1, variante: 5002, valores: ["42", "Blanco"]),
            ServidorTiendaNubeFalso.Producto(3, "BP1027", "Paleta", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "JO002-41.5", 1);
        await Guardar("P01-E01-N02", "JO002-42", 1);
        await Guardar("P01-E01-N03", "BP1027", 1);
        var armador = await Persona("armador1", "armador");
        var embalador = await Persona("embalador1", "embalador");
        var id = (await PedidoPorNumero(armador, 1)).GetProperty("id").GetGuid();
        (await armador.PostAsync($"/api/pedidos/{id}/tomar", null)).EnsureSuccessStatusCode();
        (await Retirar(armador, id, "P01-E01-N01", "7790000004150")).EnsureSuccessStatusCode();
        (await Retirar(armador, id, "P01-E01-N02", "7790000004200")).EnsureSuccessStatusCode();
        (await Retirar(armador, id, "P01-E01-N03", "7790000102700")).EnsureSuccessStatusCode();
        var ruta = $"/api/pedidos/{id}/controles";
        var version = 0;
        async Task<HttpResponseMessage> Enviar(object datos) => await embalador.PostAsJsonAsync(ruta, datos);

        // «JO002» es de las dos variantes del pedido: el embalador elige, sin incidencia y sin pedir al encargado.
        var compartido = await Enviar(new { accion = "leer", codigo = "JO002", version, idLectura = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, compartido.StatusCode);
        var cuerpo = await Cuerpo(compartido);
        Assert.Equal("elegirVariante", cuerpo.GetProperty("motivo").GetString());
        var opciones = cuerpo.GetProperty("detalle").GetProperty("opciones").EnumerateArray().ToList();
        Assert.Equal([("41.5", "Blanco"), ("42", "Blanco")], opciones.Select(o => (o.GetProperty("talle").GetString(), o.GetProperty("color").GetString())));
        Assert.Empty((await PedidoPorNumero(embalador, 1)).GetProperty("embalaje").GetProperty("incidencias").EnumerateArray());
        var elegida = opciones[1].GetProperty("lineaId").GetGuid();
        var r = await Enviar(new { accion = "elegir", codigo = "JO002", lineaId = elegida, version, idLectura = Guid.NewGuid() });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var pedido = await Cuerpo(r);
        Assert.Equal(1, pedido.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("id").GetGuid() == elegida).GetProperty("controlado").GetDecimal());
        version = pedido.GetProperty("embalaje").GetProperty("version").GetInt32();

        // Queda una sola variante del pedido con ese código: entra directo.
        pedido = await Cuerpo(await Enviar(new { accion = "leer", codigo = "JO002", version, idLectura = Guid.NewGuid() }));
        Assert.Empty(pedido.GetProperty("embalaje").GetProperty("incidencias").EnumerateArray());
        version = pedido.GetProperty("embalaje").GetProperty("version").GetInt32();

        // Un producto que no es del pedido sigue siendo una incidencia.
        var ajeno = await Enviar(new { accion = "leer", codigo = "7790000102800", version, idLectura = Guid.NewGuid() });
        Assert.Equal("noCoincide", await Motivo(ajeno));
        pedido = await PedidoPorNumero(embalador, 1);
        Assert.Contains("no es de este pedido", Assert.Single(pedido.GetProperty("embalaje").GetProperty("incidencias").EnumerateArray()).GetString());

        var registro = Assert.Single(await EnBase(db => db.RegistrosAuditoria.AsNoTracking().Where(x => x.Accion == "Embalaje · elegir").ToListAsync()));
        Assert.Equal("embalador1", registro.Usuario);
        Assert.Contains("JO002", registro.DetalleJson);
        Assert.Contains(elegida.ToString(), registro.DetalleJson);
    }

    // ——— Casos especiales ———

    [Fact]
    public async Task Si_se_cancela_despues_de_retirar_pide_devolverlo_y_lo_que_sale_sin_registrar_pide_de_donde()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "JO002-41.5", 1);
        await Guardar("P01-E01-N02", "BP1028", 1);
        var armador = await Persona("armador1", "armador");
        var uno = (await PedidoPorNumero(armador, 1)).GetProperty("id").GetGuid();
        (await armador.PostAsync($"/api/pedidos/{uno}/tomar", null)).EnsureSuccessStatusCode();
        (await Retirar(armador, uno, "P01-E01-N01", "7790000004150")).EnsureSuccessStatusCode();

        tn.Pedidos[1001]["status"] = "cancelled";
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        tn.Pedidos[1001]["shipping_status"] = "unshipped";
        tn.Pedidos[1002]["shipping_status"] = "shipped";
        tn.Pedidos[1002]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        await Leer();

        var cancelado = await PedidoPorNumero(armador, 1);
        Assert.True(cancelado.GetProperty("cancelado").GetBoolean());
        Assert.True(cancelado.GetProperty("hayQueDevolver").GetBoolean());
        var linea = cancelado.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("sku").GetString() == "JO002");
        Assert.Equal(1, linea.GetProperty("sobra").GetDecimal());
        Assert.Equal("cancelado", await Motivo(await Retirar(armador, uno, "P01-E01-N01", "7790000004150")));
        var devuelto = await armador.PostAsJsonAsync($"/api/pedidos/{uno}/devoluciones",
            new { lineaId = linea.GetProperty("id").GetGuid(), ubicacionId = lugares["RECEPCION"], cantidad = 1 });
        Assert.True(devuelto.IsSuccessStatusCode, await devuelto.Content.ReadAsStringAsync());
        Assert.False((await Cuerpo(devuelto)).GetProperty("pedido").GetProperty("hayQueDevolver").GetBoolean());

        // Despachado en Tienda Nube sin retiro acá: no se descuenta solo; se dice de dónde salió (sin tomarlo).
        var dos = await PedidoPorNumero(armador, 2);
        Assert.True(dos.GetProperty("salioSinRegistrar").GetBoolean());
        Assert.Equal(1, await EnBase(db => db.Movimientos.CountAsync(m => m.ArticuloId == articulos["BP1028"])));
        var salio = await Cuerpo(await Retirar(armador, dos.GetProperty("id").GetGuid(), "P01-E01-N02", "7790000102800"));
        Assert.Equal(("Despachado", false), (salio.GetProperty("pedido").GetProperty("estado").GetString(), salio.GetProperty("pedido").GetProperty("salioSinRegistrar").GetBoolean()));
    }

    [Fact]
    public async Task Elegir_el_articulo_se_recuerda_por_variante()
    {
        if (!datos.Disponible) return;
        tn.Pedido(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla", 1, variante: 777)]);
        tn.Pedido(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla", 1, variante: 777)]);
        await Activar();
        await Leer();
        var encargado = await Persona("encargado1", "encargado");
        var armador = await Persona("armador1", "armador");
        var p = await PedidoPorNumero(encargado, 1);
        var linea = Assert.Single(p.GetProperty("lineas").EnumerateArray());
        Assert.Equal("SinEmparejar", linea.GetProperty("estado").GetString());
        var ruta = $"/api/pedidos/{p.GetProperty("id").GetGuid()}/lineas/{linea.GetProperty("id").GetGuid()}/articulo";
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PutAsJsonAsync(ruta, new { articuloId = articulos["JO002-45"] })).StatusCode);
        (await encargado.PutAsJsonAsync(ruta, new { articuloId = articulos["JO002-45"] })).EnsureSuccessStatusCode();
        // El otro pedido abierto con la misma variante, y uno nuevo, quedan emparejados.
        Assert.Equal(articulos["JO002-45"], (await PedidoPorNumero(encargado, 2)).GetProperty("lineas")[0].GetProperty("articulo").GetProperty("id").GetGuid());
        tn.Pedido(1003, DateTimeOffset.UtcNow, productos: [ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla", 1, variante: 777)]);
        await Leer();
        Assert.Equal("Elegido", (await PedidoPorNumero(encargado, 3)).GetProperty("lineas")[0].GetProperty("como").GetString());
    }

    // ——— Retiros, parciales, emparejado desde el diagnóstico, traer por número ———

    [Fact]
    public async Task Retiro_es_el_local_de_la_tienda_y_no_una_sucursal_del_correo_y_lo_parcial_no_es_embalado()
    {
        if (!datos.Disponible) return;
        JsonObject Paleta() => ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1);
        tn.Pedido(1001, Ayer, entrega: "local", productos: [Paleta()]);
        tn.Pedido(1002, Ayer, entrega: "sucursal", productos: [Paleta()]);
        tn.Pedido(1003, Ayer, entrega: "domicilio", productos: [Paleta()]);
        // Sin órdenes de despacho: los campos del pedido (shipping «branch»).
        tn.Pedido(1004, Ayer, entrega: "local", conDespachos: false, productos: [Paleta()]);
        tn.Pedido(1005, Ayer, envio: "partially_packed", productos: [Paleta()]);
        tn.Pedido(1006, Ayer, envio: "partially_fulfilled", entrega: "sucursal", productos: [Paleta()]);
        tn.Pedido(1007, Ayer, envio: "shipped", productos: [Paleta()]);
        await Conectar();
        var d = await Cuerpo(await admin.PostAsync("/api/tiendanube/diagnostico", null));
        Assert.Equal((2, 5, 1, 2), (d.GetProperty("retiro").GetInt32(), d.GetProperty("envio").GetInt32(), d.GetProperty("yaEmbalados").GetInt32(),
            d.GetProperty("parciales").GetInt32()));
        var entregas = d.GetProperty("entregas").EnumerateArray().Select(e => (e.GetProperty("nombre").GetString(), e.GetProperty("retiro").GetBoolean(),
            e.GetProperty("criterio").GetString()!, e.GetProperty("pedidos").GetInt32())).ToList();
        Assert.Contains(("Empire Padel", true, "orden de despacho: tipo pickup, transportista locale", 1), entregas);
        Assert.Contains(("Empire Padel", true, "pedido: shipping_pickup_type pickup, shipping branch, con local", 1), entregas);
        Assert.Contains(("Punto de retiro", false, "orden de despacho: tipo pickup, transportista api", 2), entregas);
        Assert.Contains(entregas, e => e.Item1 == "Correo Argentino a domicilio" && !e.Item2);
        // Se piden las órdenes de despacho: sin ellas, Tienda Nube manda sólo los Id.
        Assert.All(tn.Recibidos.Where(p => p.Ruta.EndsWith("/orders")), p => Assert.Equal("fulfillment_orders", p.Consulta["aggregates"]));

        (await admin.PutAsJsonAsync("/api/tiendanube/activa", new { activa = true })).EnsureSuccessStatusCode();
        await Leer();
        var lista = (await admin.GetFromJsonAsync<JsonElement>("/api/pedidos"))!.GetProperty("pedidos").EnumerateArray()
            .ToDictionary(p => p.GetProperty("numero").GetInt64(), p => (p.GetProperty("retiro").GetBoolean(), p.GetProperty("formaEntrega").GetString()));
        // Lo parcialmente embalado o despachado entra en la carga inicial; lo despachado del todo, no.
        Assert.Equal([1, 2, 3, 4, 5, 6], lista.Keys.Order());
        Assert.Equal((true, "Empire Padel"), lista[1]);
        Assert.Equal((false, "Punto de retiro"), lista[2]);
        Assert.Equal((true, "Empire Padel"), lista[4]);
        Assert.False((await PedidoPorNumero(admin, 5)).GetProperty("salioSinRegistrar").GetBoolean());
        Assert.Equal("Empire Padel", (await PedidoPorNumero(admin, 1)).GetProperty("formaEntrega").GetString());
    }

    [Fact]
    public async Task Los_productos_sin_emparejar_se_resuelven_desde_el_diagnostico_por_variante_con_candidatos_y_sugerencia()
    {
        if (!datos.Disponible) return;
        var ids = await EnBase(async db =>
        {
            var detalle = 900L;
            Articulo Nuevo(string codigo, string? talle, string? color, decimal stock, string? nombre = null)
            {
                var a = new Articulo { Codigo = codigo, IdDetalle = detalle++, Nombre = nombre ?? $"Artículo {codigo}", Talle = talle, Color = color, Stock = stock, Busqueda = codigo.ToLowerInvariant() };
                db.Articulos.Add(a);
                return a;
            }
            var r = new Dictionary<string, Guid>
            {
                ["A206-Azul"] = Nuevo("A206", null, "Azul", 3).Id, ["A206-Blanco"] = Nuevo("A206", null, "Blanco", 1).Id, ["A206-Rojo"] = Nuevo("A206", null, "Rojo", 0).Id,
                ["A314-SM"] = Nuevo("A314", "S-M", "Blanco", 2).Id, ["A314-LXL"] = Nuevo("A314", "L-XL", "Blanco", 4).Id, ["A314-LXL-N"] = Nuevo("A314", "L-XL", "Negro", 1).Id,
            };
            for (var i = 1; i <= 15; i++) r[$"B100-{i}"] = Nuevo("B100", null, null, i, $"Pelota modelo {i}").Id;
            await db.SaveChangesAsync();
            return r;
        });
        JsonObject Paleta(string color, long variante) => ServidorTiendaNubeFalso.Producto(1, "A206", $"Paleta Nox Series {color}", 1, variante: variante);
        tn.Pedido(1001, Ayer, productos: [Paleta("Blue", 7001)]);
        tn.Pedido(1002, Ayer, productos: [Paleta("White", 7002)]);
        tn.Pedido(1003, Ayer, productos: [Paleta("Blue", 7001)]);
        tn.Pedido(1004, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "A314", "Remera Dry", 1, variante: 7003, valores: ["Blanco", "L/XL"])]);
        tn.Pedido(1005, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "B100", "Pelotas", 1, variante: 7004)]);
        await Conectar();
        var d = await Cuerpo(await admin.PostAsync("/api/tiendanube/diagnostico", null));
        var sin = d.GetProperty("sinEmparejar").EnumerateArray().ToList();
        // Una fila por variante (Blue y White comparten SKU), la de más pedidos primero.
        Assert.Equal([7001L, 7002L, 7003L, 7004L], sin.Select(s => s.GetProperty("idVariante").GetInt64()).Take(1).Concat(sin.Skip(1).Select(s => s.GetProperty("idVariante").GetInt64()).Order()));
        Assert.Equal(2, sin[0].GetProperty("pedidos").GetInt32());
        Guid? Sugerido(long variante) => sin.Single(s => s.GetProperty("idVariante").GetInt64() == variante).GetProperty("sugerido") is { ValueKind: JsonValueKind.String } g ? g.GetGuid() : null;
        Assert.Equal(ids["A206-Azul"], Sugerido(7001));
        Assert.Equal(ids["A206-Blanco"], Sugerido(7002));
        Assert.Equal(ids["A314-LXL"], Sugerido(7003));
        Assert.Null(Sugerido(7004));
        var candidatos = sin[0].GetProperty("candidatos").EnumerateArray().ToList();
        Assert.Equal(3, candidatos.Count);
        Assert.Contains(candidatos, c => c.GetProperty("color").GetString() == "Azul" && c.GetProperty("stock").GetDecimal() == 3);
        Assert.Equal(15, sin.Single(s => s.GetProperty("idVariante").GetInt64() == 7004).GetProperty("candidatos").GetArrayLength());

        // Sólo el administrador, y nunca solo: lo confirma una persona. Antes de que llegue un pedido, queda recordado.
        var encargado = await Persona("encargado1", "encargado");
        Assert.Equal(HttpStatusCode.Forbidden, (await encargado.PostAsJsonAsync("/api/tiendanube/diagnostico/elegir", new { idVariante = 7001, articuloId = ids["A206-Azul"] })).StatusCode);
        var r = await Cuerpo(await admin.PostAsJsonAsync("/api/tiendanube/diagnostico/elegir", new { idVariante = 7001, articuloId = ids["A206-Azul"] }));
        Assert.Equal(0, r.GetProperty("lineas").GetInt32());
        (await admin.PutAsJsonAsync("/api/tiendanube/activa", new { activa = true })).EnsureSuccessStatusCode();
        await Leer();
        var linea = (await PedidoPorNumero(admin, 1)).GetProperty("lineas")[0];
        Assert.Equal(("Emparejada", "Elegido"), (linea.GetProperty("estado").GetString(), linea.GetProperty("como").GetString()));
        // Con pedidos ya leídos, se aplica a los abiertos con esa variante.
        Assert.Equal(1, (await Cuerpo(await admin.PostAsJsonAsync("/api/tiendanube/diagnostico/elegir", new { idVariante = 7003, articuloId = ids["A314-LXL"] })))
            .GetProperty("lineas").GetInt32());
        Assert.Equal("Emparejada", (await PedidoPorNumero(admin, 4)).GetProperty("lineas")[0].GetProperty("estado").GetString());
        var elegidas = (await admin.GetFromJsonAsync<JsonElement>("/api/tiendanube"))!.GetProperty("diagnostico").GetProperty("elegidas").EnumerateArray()
            .Select(e => e.GetProperty("idVariante").GetInt64()).Order().ToList();
        Assert.Equal([7001L, 7003L], elegidas);
        Assert.Equal(2, await EnBase(db => db.RegistrosAuditoria.CountAsync(x => x.Accion == "Emparejar desde el diagnóstico")));
    }

    [Fact]
    public async Task El_administrador_trae_por_numero_un_pedido_pagado_aunque_figure_embalado()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, envio: "unshipped");
        PedidoSimple(1002, Ayer, envio: "unshipped");
        tn.Pedidos[1002]["contact_name"] = "Comprador 1"; // «q» también busca en el nombre: vale sólo el número exacto.
        tn.Pedido(1003, Ayer, pago: "pending", productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1)]);
        await Conectar();
        Assert.Equal("sinActivar", await Motivo(await admin.PostAsJsonAsync("/api/tiendanube/pedidos/traer", new { numero = 1 })));
        await Activar();
        await Leer();
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>("/api/pedidos"))!.GetProperty("pedidos").EnumerateArray());

        var encargado = await Persona("encargado1", "encargado");
        Assert.Equal(HttpStatusCode.Forbidden, (await encargado.PostAsJsonAsync("/api/tiendanube/pedidos/traer", new { numero = 1 })).StatusCode);
        Assert.Equal("noEncontrado", await Motivo(await admin.PostAsJsonAsync("/api/tiendanube/pedidos/traer", new { numero = 99 })));
        Assert.Equal("sinPagar", await Motivo(await admin.PostAsJsonAsync("/api/tiendanube/pedidos/traer", new { numero = 3 })));
        // Primero muestra qué se va a traer, sin guardar nada.
        var vista = await Cuerpo(await admin.PostAsJsonAsync("/api/tiendanube/pedidos/traer", new { numero = 1 }));
        Assert.Equal((true, 1L, "embalado", false), (vista.GetProperty("confirmar").GetBoolean(), vista.GetProperty("numero").GetInt64(),
            vista.GetProperty("envio").GetString(), vista.GetProperty("yaEsta").GetBoolean()));
        Assert.Equal(0, await EnBase(db => db.Pedidos.CountAsync()));
        var traido = await Cuerpo(await admin.PostAsJsonAsync("/api/tiendanube/pedidos/traer", new { numero = 1, confirmar = true }));
        Assert.Equal("Nuevo", traido.GetProperty("resultado").GetString());
        var p = await PedidoPorNumero(admin, 1);
        Assert.Equal(("PorPreparar", false, "admin"), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean(), p.GetProperty("traidoPor").GetString()));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(x => x.Accion == "Traer pedido por número")));
        Assert.Equal(1, await EnBase(db => db.Pedidos.CountAsync()));

        // Sigue embalado en Tienda Nube y cambia: no queda «salió sin registrar». Si lo despachan con stock ubicado, sí.
        await Guardar("P01-E01-N01", "BP1027", 1);
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        await Leer();
        Assert.False((await PedidoPorNumero(admin, 1)).GetProperty("salioSinRegistrar").GetBoolean());
        tn.Pedidos[1001]["shipping_status"] = "shipped";
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow.AddSeconds(1));
        await Leer();
        var despachado = await PedidoPorNumero(admin, 1);
        Assert.Equal(("Despachado", true), (despachado.GetProperty("estado").GetString(), despachado.GetProperty("salioSinRegistrar").GetBoolean()));
    }

    [Fact]
    public async Task Si_no_hay_pedidos_dice_por_que_sin_conectar_sin_activar_con_error_o_al_dia()
    {
        if (!datos.Disponible) return;
        var armador = await Persona("armador1", "armador");
        async Task<(string, string?)> Estado(HttpClient c)
        {
            var t = (await c.GetFromJsonAsync<JsonElement>("/api/pedidos"))!.GetProperty("tiendaNube");
            return (t.GetProperty("estado").GetString()!, t.GetProperty("error").ValueKind == JsonValueKind.String ? t.GetProperty("error").GetString() : null);
        }
        Assert.Equal("sinConectar", (await Estado(armador)).Item1);
        await Conectar();
        Assert.Equal("sinActivar", (await Estado(armador)).Item1);
        await Activar();
        Assert.Equal("sinRevisar", (await Estado(armador)).Item1);
        await Leer();
        Assert.Equal(("alDia", null), await Estado(armador));
        tn.Fallar(p => p.Ruta.EndsWith("/orders"), () => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") }, veces: 20);
        try { await Leer(); } catch (TiendaNubeException) { }
        // El detalle del error, sólo para el administrador.
        Assert.Equal(("conError", null), await Estado(armador));
        var (estado, error) = await Estado(admin);
        Assert.Equal("conError", estado);
        Assert.False(string.IsNullOrEmpty(error));
    }

    // ——— Sale del local ———

    private async Task MarcarLocal(params string[] claves)
    {
        var r = await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = claves.Select(c => articulos[c]).ToArray(), enLocal = true });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> DelLocal(HttpClient c, Guid pedido, Guid linea, decimal cantidad, Guid idLectura, bool volver = false) =>
        c.PostAsJsonAsync($"/api/pedidos/{pedido}/lineas/{linea}/local", new { cantidad, idLectura, volver });

    private static Guid Linea(JsonElement pedido, string sku) =>
        pedido.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("sku").GetString() == sku).GetProperty("id").GetGuid();

    private static JsonElement LineaDe(JsonElement pedido, string sku) =>
        pedido.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("sku").GetString() == sku);

    [Fact]
    public async Task Sale_del_local_en_parte_cuenta_como_retirado_avisa_si_supera_a_Dux_y_no_cuenta_dos_veces()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 3),
            ServidorTiendaNubeFalso.Producto(2, "JO002", "Zapatilla Joma", 1, variante: 5001, valores: ["41,5", "Blanco"])]);
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "PEL-3", "Pelotas", 1)]);
        await Activar();
        await Leer();
        await MarcarLocal("BP1028", "PEL-3");
        await Guardar("P01-E01-N01", "JO002-41.5", 1);
        await Guardar("P01-E01-N02", "BP1028", 1);
        var armador = await Persona("armador1", "armador");
        var otro = await Persona("armador2", "armador");
        var p = await PedidoPorNumero(armador, 1);
        var id = p.GetProperty("id").GetGuid();
        var paleta = Linea(p, "BP1028");
        var zapatilla = Linea(p, "JO002");

        Assert.Equal("sinTomar", await Motivo(await DelLocal(armador, id, paleta, 1, Guid.NewGuid())));
        (await armador.PostAsync($"/api/pedidos/{id}/tomar", null)).EnsureSuccessStatusCode();
        Assert.Equal("tomado", await Motivo(await DelLocal(otro, id, paleta, 1, Guid.NewGuid())));
        Assert.Equal("noLocal", await Motivo(await DelLocal(armador, id, zapatilla, 1, Guid.NewGuid())));
        // Una línea sale en parte del depósito y en parte del local.
        (await Retirar(armador, id, "P01-E01-N02", "7790000102800")).EnsureSuccessStatusCode();
        Assert.Equal("deMas", await Motivo(await DelLocal(armador, id, paleta, 3, Guid.NewGuid())));
        var lectura = Guid.NewGuid();
        var r = await DelLocal(armador, id, paleta, 2, lectura);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var cuerpo = await Cuerpo(r);
        Assert.Equal(JsonValueKind.Null, cuerpo.GetProperty("aviso").ValueKind);
        var linea = LineaDe(cuerpo.GetProperty("pedido"), "BP1028");
        Assert.Equal((3m, 2m, 0m), (linea.GetProperty("retirado").GetDecimal(), linea.GetProperty("delLocal").GetDecimal(), linea.GetProperty("falta").GetDecimal()));
        // Se cortó el wifi y se reintenta: no se cuenta dos veces; con otra cantidad, frena.
        Assert.True((await Cuerpo(await DelLocal(armador, id, paleta, 2, lectura))).GetProperty("repetido").GetBoolean());
        Assert.Equal("lecturaRepetida", await Motivo(await DelLocal(armador, id, paleta, 1, lectura)));
        Assert.Equal(2, await EnBase(db => db.LineasPedido.Where(l => l.Id == paleta).Select(l => l.DelLocal).SingleAsync()));
        var fin = await Cuerpo(await Retirar(armador, id, "P01-E01-N01", "7790000004150"));
        Assert.Equal(("Armado", "armador1"), (fin.GetProperty("pedido").GetProperty("estado").GetString(), fin.GetProperty("pedido").GetProperty("armadoPor").GetString()));
        // No hubo movimiento del local: sólo los dos retiros del depósito.
        Assert.Equal(2, await EnBase(db => db.Movimientos.CountAsync(m => m.LineaPedidoId != null)));

        // La conciliación y el cálculo del local: ya no está pagado sin retirar, así que el local queda en lo que dice Dux.
        var fila = (await admin.GetFromJsonAsync<JsonElement>("/api/pedidos/comparacion?tipo=todas&buscar=BP1028"))
            .GetProperty("filas").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == articulos["BP1028"]);
        Assert.Equal((0m, 5m), (fila.GetProperty("pendiente").GetDecimal(), fila.GetProperty("local").GetDecimal()));

        // El embalaje controla lo que salió del local como cualquier retiro.
        var embalador = await Persona("embalador1", "embalador");
        for (var i = 0; i < 3; i++) (await embalador.PostAsJsonAsync($"/api/pedidos/{id}/controles", new { codigo = "7790000102800" })).EnsureSuccessStatusCode();
        var controlado = await Cuerpo(await embalador.PostAsJsonAsync($"/api/pedidos/{id}/controles", new { codigo = "7790000004150" }));
        Assert.Equal("Controlado", controlado.GetProperty("estado").GetString());
        Assert.Equal("estado", await Motivo(await DelLocal(armador, id, paleta, 1, Guid.NewGuid(), volver: true)));

        // Más de lo que el local tendría según Dux (PEL-3: Dux −2): avisa sin frenar.
        var dos = await PedidoPorNumero(armador, 2);
        var idDos = dos.GetProperty("id").GetGuid();
        (await armador.PostAsync($"/api/pedidos/{idDos}/tomar", null)).EnsureSuccessStatusCode();
        var lecturaPelotas = Guid.NewGuid();
        var pelotas = await Cuerpo(await DelLocal(armador, idDos, Linea(dos, "PEL-3"), 1, lecturaPelotas));
        Assert.Contains("Según Dux en el local hay 0", pelotas.GetProperty("aviso").GetString());
        // Si se cortó el wifi, el reintento trae el mismo aviso.
        Assert.Equal(pelotas.GetProperty("aviso").GetString(), (await Cuerpo(await DelLocal(armador, idDos, Linea(dos, "PEL-3"), 1, lecturaPelotas))).GetProperty("aviso").GetString());
        Assert.Equal("Armado", pelotas.GetProperty("pedido").GetProperty("estado").GetString());
        // Antes del control se puede deshacer: vuelve a armarse, tomado por quien deshace.
        var deshecho = await Cuerpo(await DelLocal(armador, idDos, Linea(dos, "PEL-3"), 1, Guid.NewGuid(), volver: true));
        Assert.Equal(("Armando", "armador1"), (deshecho.GetProperty("pedido").GetProperty("estado").GetString(), deshecho.GetProperty("pedido").GetProperty("armandoPor").GetString()));
        Assert.Equal(0, LineaDe(deshecho.GetProperty("pedido"), "PEL-3").GetProperty("delLocal").GetDecimal());

        var auditoria = await EnBase(db => db.RegistrosAuditoria.AsNoTracking().Where(x => x.Entidad == "LineaPedido").OrderBy(x => x.Id).Select(x => x.Accion).ToListAsync());
        Assert.Equal([Preparacion.SalioDelLocal, Preparacion.SalioDelLocal, Preparacion.DeshizoDelLocal], auditoria);
    }

    [Fact]
    public async Task Lo_que_salio_del_local_vuelve_si_se_cancela_y_lo_que_salio_sin_registrar_se_cierra_sin_quedar_trabado()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1)]);
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta", 1)]);
        PedidoSimple(1003, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1), ServidorTiendaNubeFalso.Producto(2, "CESPED", "Colocación", 1)]);
        await Activar();
        await Leer();
        await MarcarLocal("BP1028");
        await Guardar("P01-E01-N01", "BP1027", 1);
        // Con stock ubicado también en el depósito: al despacharse en Tienda Nube queda «falta registrar de dónde salió».
        await Guardar("P01-E01-N02", "BP1028", 1);
        var armador = await Persona("armador1", "armador");
        var encargado = await Persona("encargado1", "encargado");

        // Salió del local y después se canceló: se confirma que volvió al local.
        var uno = await PedidoPorNumero(armador, 1);
        var idUno = uno.GetProperty("id").GetGuid();
        (await armador.PostAsync($"/api/pedidos/{idUno}/tomar", null)).EnsureSuccessStatusCode();
        (await DelLocal(armador, idUno, Linea(uno, "BP1028"), 1, Guid.NewGuid())).EnsureSuccessStatusCode();
        tn.Pedidos[1001]["status"] = "cancelled";
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        // Los otros dos salieron de la tienda sin que acá se registrara nada.
        foreach (var n in new[] { 1002L, 1003L })
        {
            tn.Pedidos[n]["shipping_status"] = "shipped";
            tn.Pedidos[n]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        }
        await Leer();
        var cancelado = await PedidoPorNumero(armador, 1);
        Assert.True(cancelado.GetProperty("hayQueDevolver").GetBoolean());
        Assert.Equal("cancelado", await Motivo(await DelLocal(armador, idUno, Linea(uno, "BP1028"), 1, Guid.NewGuid())));
        var volvio = await Cuerpo(await DelLocal(armador, idUno, Linea(uno, "BP1028"), 1, Guid.NewGuid(), volver: true));
        Assert.False(volvio.GetProperty("pedido").GetProperty("hayQueDevolver").GetBoolean());
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(x => x.Accion == Preparacion.VolvioAlLocal)));

        // Salió sin registrar: ya está despachado (lo despachó Tienda Nube); se dice que salió del local (sin tomarlo) y se
        // quita la marca.
        var dos = await PedidoPorNumero(armador, 2);
        Assert.Equal(("Despachado", true, "Tienda Nube"), (dos.GetProperty("estado").GetString(), dos.GetProperty("salioSinRegistrar").GetBoolean(),
            dos.GetProperty("despachadoPor").GetString()));
        var salio = await Cuerpo(await DelLocal(armador, dos.GetProperty("id").GetGuid(), Linea(dos, "BP1028"), 1, Guid.NewGuid()));
        Assert.Equal(("Despachado", false), (salio.GetProperty("pedido").GetProperty("estado").GetString(), salio.GetProperty("pedido").GetProperty("salioSinRegistrar").GetBoolean()));

        // Salió sin registrar con algo del depósito y algo que no sale: se registra la paleta y, al marcar el resto «No sale
        // del depósito», ya no queda nada por registrar y se cierra como despachado (antes Destrabar lo salteaba).
        var tres = await PedidoPorNumero(armador, 3);
        var idTres = tres.GetProperty("id").GetGuid();
        (await Retirar(armador, idTres, "P01-E01-N01", "7790000102700")).EnsureSuccessStatusCode();
        Assert.True((await PedidoPorNumero(armador, 3)).GetProperty("salioSinRegistrar").GetBoolean());
        (await encargado.PutAsJsonAsync($"/api/pedidos/{idTres}/lineas/{Linea(tres, "CESPED")}/articulo", new { noSeArma = true })).EnsureSuccessStatusCode();
        var cerrado = await PedidoPorNumero(armador, 3);
        // Lo despachó Tienda Nube: se conserva; quién registró cada cosa queda en los movimientos y la auditoría.
        Assert.Equal(("Despachado", false, "Tienda Nube", "armador1"), (cerrado.GetProperty("estado").GetString(), cerrado.GetProperty("salioSinRegistrar").GetBoolean(),
            cerrado.GetProperty("despachadoPor").GetString(), cerrado.GetProperty("armadoPor").GetString()));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(x => x.Accion == "Salida registrada sin más retiros")));
    }

    [Fact]
    public async Task Salio_sin_registrar_sin_nada_retirado_se_cierra_al_marcar_no_se_guarda()
    {
        if (!datos.Disponible) return;
        // Con stock ubicado queda «falta registrar»; al marcarlo «no se guarda en el depósito» ya no hay nada que registrar.
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "CESPED", "Colocación", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "CESPED", 1);
        tn.Pedidos[1001]["shipping_status"] = "shipped";
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        await Leer();
        var encargado = await Persona("encargado1", "encargado");
        Assert.True((await PedidoPorNumero(encargado, 1)).GetProperty("salioSinRegistrar").GetBoolean());
        var r = await admin.PostAsJsonAsync("/api/stock/movimientos", new { articuloId = articulos["CESPED"], cantidad = 1, desdeId = lugares["P01-E01-N01"] });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        (await encargado.PutAsJsonAsync("/api/stock/articulos/no-se-guarda", new { ids = new[] { articulos["CESPED"] }, noSeGuarda = true })).EnsureSuccessStatusCode();
        var p = await PedidoPorNumero(encargado, 1);
        Assert.Equal(("Despachado", false), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean()));
    }

    [Fact]
    public async Task Un_pedido_a_medio_armar_que_cambia_y_se_despacha_en_la_misma_lectura_no_queda_trabado()
    {
        if (!datos.Disponible) return;
        JsonObject Jo() => ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla Joma", 1, variante: 5001, valores: ["41,5", "Blanco"]);
        PedidoSimple(1001, Ayer, productos: [Jo(), ServidorTiendaNubeFalso.Producto(2, "BP1028", "Paleta", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "JO002-41.5", 1);
        var armador = await Persona("armador1", "armador");
        var id = (await PedidoPorNumero(armador, 1)).GetProperty("id").GetGuid();
        (await armador.PostAsync($"/api/pedidos/{id}/tomar", null)).EnsureSuccessStatusCode();
        (await Retirar(armador, id, "P01-E01-N01", "7790000004150")).EnsureSuccessStatusCode();
        // En la misma lectura: sacaron la paleta y lo despacharon.
        tn.Pedidos[1001]["products"] = new JsonArray(Jo());
        tn.Pedidos[1001]["shipping_status"] = "shipped";
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        await Leer();
        var p = await PedidoPorNumero(armador, 1);
        Assert.Equal(("Despachado", "armador1", "Tienda Nube", false), (p.GetProperty("estado").GetString(), p.GetProperty("armadoPor").GetString(),
            p.GetProperty("despachadoPor").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean()));
    }

    // ——— El estado sigue a Tienda Nube ———

    private void Cambiar(long id, string envio, int segundos = 0)
    {
        tn.Pedidos[id]["shipping_status"] = envio;
        tn.Pedidos[id]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow.AddSeconds(segundos));
    }

    [Fact]
    public async Task Embalado_en_Tienda_Nube_sigue_por_preparar_con_la_marca_y_se_arma_normalmente()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "BP1027", 1);
        Cambiar(1001, "unshipped");
        await Leer();
        var armador = await Persona("armador1", "armador");
        var p = await PedidoPorNumero(armador, 1);
        Assert.Equal(("PorPreparar", false, "unshipped"), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean(),
            p.GetProperty("envioTienda").GetString()));
        // Desde cuándo: el envío desde la modificación que lo trajo; el estado de MoroRack, desde que entró.
        Assert.Equal(DateTimeOffset.Parse(tn.Pedidos[1001]["updated_at"]!.GetValue<string>()), p.GetProperty("envioTiendaDesde").GetDateTimeOffset());
        var desde = p.GetProperty("estadoDesde").GetDateTimeOffset();
        var id = p.GetProperty("id").GetGuid();
        (await armador.PostAsync($"/api/pedidos/{id}/tomar", null)).EnsureSuccessStatusCode();
        var armado = await Cuerpo(await Retirar(armador, id, "P01-E01-N01", "7790000102700"));
        Assert.Equal("Armado", armado.GetProperty("pedido").GetProperty("estado").GetString());
        Assert.True(armado.GetProperty("pedido").GetProperty("estadoDesde").GetDateTimeOffset() > desde);
        var fila = (await armador.GetFromJsonAsync<JsonElement>("/api/pedidos")).GetProperty("pedidos").EnumerateArray().Single();
        Assert.Equal("unshipped", fila.GetProperty("envioTienda").GetString());
    }

    [Fact]
    public async Task Despachado_en_Tienda_Nube_sin_stock_ubicado_se_cierra_solo_y_queda_registrado()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1)]);
        await Activar();
        await Leer();
        async Task<JsonElement> Fila() => (await admin.GetFromJsonAsync<JsonElement>("/api/pedidos/comparacion?tipo=todas&buscar=BP1027"))
            .GetProperty("filas").EnumerateArray().Single();
        Assert.Equal(1m, (await Fila()).GetProperty("pendiente").GetDecimal());
        Cambiar(1001, "shipped");
        await Leer();
        var p = await PedidoPorNumero(admin, 1);
        Assert.Equal(("Despachado", false, "Tienda Nube"), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean(),
            p.GetProperty("despachadoPor").GetString()));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == ImportadorPedidos.CerradoSolo && r.Usuario == "Tienda Nube")));
        Assert.Equal(0, await EnBase(db => db.Movimientos.CountAsync()));
        // La comparación ya no lo suma a Dux ni lo cuenta como salida sin registrar.
        var fila = await Fila();
        Assert.Equal((0m, 0m), (fila.GetProperty("pendiente").GetDecimal(), fila.GetProperty("salidaSinRegistrar").GetDecimal()));
        // Una lectura más no lo cambia.
        await Leer();
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == ImportadorPedidos.CerradoSolo)));
    }

    [Fact]
    public async Task Despachado_con_una_linea_sin_emparejar_cuyo_codigo_no_tiene_stock_ubicado_se_cierra_solo()
    {
        if (!datos.Disponible) return;
        // ZZZ-NADA no es ningún artículo de Dux, y BP1027 no tiene stock ubicado: no hay nada que descontar.
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1), ServidorTiendaNubeFalso.Producto(2, "ZZZ-NADA", "Regalo con código", 1)]);
        await Activar();
        await Leer();
        Cambiar(1002, "shipped");
        await Leer();
        var p = await PedidoPorNumero(admin, 2);
        Assert.Equal(("Despachado", false), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean()));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == ImportadorPedidos.CerradoSolo)));
        Assert.Equal(0, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == ImportadorPedidos.FaltaRegistrar)));
    }

    [Fact]
    public async Task Despachado_con_una_linea_sin_emparejar_cuyo_codigo_tiene_stock_ubicado_lo_decide_una_persona()
    {
        if (!datos.Disponible) return;
        // JO002 sin variante no se empareja sola (tiene tres talles), y uno de sus talles tiene stock ubicado.
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1), ServidorTiendaNubeFalso.Producto(2, "JO002", "Zapatilla sin talle", 1)]);
        await Activar();
        await Leer();
        Assert.Null(await EnBase(db => db.LineasPedido.Where(l => l.Sku == "JO002").Select(l => l.ArticuloId).SingleAsync()));
        await Guardar("P01-E01-N01", "JO002-42", 1);
        Cambiar(1002, "shipped");
        await Leer();
        var p = await PedidoPorNumero(admin, 2);
        Assert.Equal(("Despachado", true), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean()));
        Assert.Equal(0, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == ImportadorPedidos.CerradoSolo)));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == ImportadorPedidos.FaltaRegistrar)));
    }

    [Fact]
    public async Task Despachado_con_una_linea_sin_SKU_lo_decide_una_persona()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1), ServidorTiendaNubeFalso.Producto(2, null, "Regalo sin código", 1)]);
        await Activar();
        await Leer();
        Cambiar(1002, "shipped");
        await Leer();
        var p = await PedidoPorNumero(admin, 2);
        Assert.Equal(("Despachado", true), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean()));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == ImportadorPedidos.FaltaRegistrar)));
    }

    [Fact]
    public async Task El_pedido_que_vuelve_por_el_margen_sin_cambios_no_cuenta_como_actualizado_pero_se_recalcula()
    {
        if (!datos.Disponible) return;
        // Modificado hace un minuto: la revisión siguiente lo vuelve a traer por el margen de 10 minutos.
        PedidoSimple(1001, DateTimeOffset.UtcNow.AddMinutes(-1), productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1)]);
        await Activar();
        await Leer();
        // Tienda Nube no lo modificó, pero el margen lo trae otra vez: no es «actualizado».
        var otra = await Leer();
        Assert.Equal((1, 0, 0), (otra!.Leidos, otra.Nuevos, otra.Actualizados));
        // Lo mismo, pero quedó trabado («falta registrar» con un envío sin despachar): se recalcula, se destraba y sí cuenta.
        await EnBase(db => db.Pedidos.ExecuteUpdateAsync(s => s.SetProperty(p => p.SalioSinRegistrar, true)));
        var destrabado = await Leer();
        Assert.Equal(1, destrabado!.Actualizados);
        Assert.False((await PedidoPorNumero(admin, 1)).GetProperty("salioSinRegistrar").GetBoolean());
    }

    [Fact]
    public async Task La_relectura_destraba_sin_que_Tienda_Nube_los_modifique_y_resume_que_paso_con_cada_uno()
    {
        if (!datos.Disponible) return;
        // 1: trabado por «embalado». 2: despachado en Tienda Nube sin stock ubicado. 3: despachado con stock, ya marcado de antes.
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1)]);
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1028", "Paleta 2", 1)]);
        PedidoSimple(1003, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "CESPED", "Césped", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "CESPED", 2);
        Cambiar(1003, "shipped");
        await Leer();
        Assert.True((await PedidoPorNumero(admin, 3)).GetProperty("salioSinRegistrar").GetBoolean());
        // Sin tocar la fecha de modificación de Tienda Nube: el 1 queda trabado como antes y el 2 figura despachado allá.
        tn.Pedidos[1002]["shipping_status"] = "shipped";
        await EnBase(db => db.Pedidos.Where(p => p.Numero == 1).ExecuteUpdateAsync(s => s.SetProperty(p => p.SalioSinRegistrar, true)));

        await using var alcance = api.Services.CreateAsyncScope();
        var resumen = await alcance.ServiceProvider.GetRequiredService<LecturaTiendaNube>().Releer(CancellationToken.None);
        Assert.Equal(new ResumenRelectura(3, CerradosSolos: 1, PorRegistrar: 1, PorPreparar: 1), resumen);
        Assert.Equal(("PorPreparar", false), ((await PedidoPorNumero(admin, 1)).GetProperty("estado").GetString(), (await PedidoPorNumero(admin, 1)).GetProperty("salioSinRegistrar").GetBoolean()));
        Assert.Equal(("Despachado", false), ((await PedidoPorNumero(admin, 2)).GetProperty("estado").GetString(), (await PedidoPorNumero(admin, 2)).GetProperty("salioSinRegistrar").GetBoolean()));
        Assert.True((await PedidoPorNumero(admin, 3)).GetProperty("salioSinRegistrar").GetBoolean());
    }

    [Fact]
    public async Task Despachado_con_stock_ubicado_falta_registrar_y_el_encargado_lo_cierra_sin_descontar()
    {
        if (!datos.Disponible) return;
        // Dux tiene 4 de JO002 41.5 (ya descontó los 2 del pedido) y en el depósito hay 4: salieron del local.
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla", 2, variante: 5001, valores: ["41,5", "Blanco"])]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "JO002-41.5", 4);
        async Task<JsonElement> Fila() => (await admin.GetFromJsonAsync<JsonElement>("/api/pedidos/comparacion?tipo=todas&buscar=JO002"))
            .GetProperty("filas").EnumerateArray().Single(f => f.GetProperty("talle").GetString() == "41.5");
        Cambiar(1001, "shipped");
        await Leer();
        var encargado = await Persona("encargado1", "encargado");
        var armador = await Persona("armador1", "armador");
        var p = await PedidoPorNumero(encargado, 1);
        Assert.Equal(("Despachado", true), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean()));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == ImportadorPedidos.FaltaRegistrar)));
        // Nunca se descuenta solo: sigue lo mismo en el depósito, y la comparación lo muestra como salida sin registrar.
        Assert.Equal(1, await EnBase(db => db.Movimientos.CountAsync()));
        var antes = await Fila();
        Assert.Equal((0m, 2m, true), (antes.GetProperty("pendiente").GetDecimal(), antes.GetProperty("salidaSinRegistrar").GetDecimal(),
            antes.GetProperty("conDiferencia").GetBoolean()));
        // Aparece en la lista aunque haya pasado más de una semana.
        var lista = (await encargado.GetFromJsonAsync<JsonElement>("/api/pedidos")).GetProperty("pedidos").EnumerateArray().Single();
        Assert.True(lista.GetProperty("salioSinRegistrar").GetBoolean());

        var id = p.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PostAsJsonAsync($"/api/pedidos/{id}/cerrar-sin-descontar", new { motivo = "Salió del local" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await encargado.PostAsJsonAsync($"/api/pedidos/{id}/cerrar-sin-descontar", new { motivo = " " })).StatusCode);
        var cerrado = await Cuerpo(await encargado.PostAsJsonAsync($"/api/pedidos/{id}/cerrar-sin-descontar", new { motivo = "Salió del local" }));
        Assert.Equal(("Despachado", false, "Tienda Nube"), (cerrado.GetProperty("estado").GetString(), cerrado.GetProperty("salioSinRegistrar").GetBoolean(),
            cerrado.GetProperty("despachadoPor").GetString()));
        Assert.Equal("estado", await Motivo(await encargado.PostAsJsonAsync($"/api/pedidos/{id}/cerrar-sin-descontar", new { motivo = "Otra vez" })));
        var registro = await EnBase(db => db.RegistrosAuditoria.AsNoTracking().SingleAsync(r => r.Accion == "Cerrado sin descontar"));
        Assert.Equal("encargado1", registro.Usuario);
        Assert.Equal("Salió del local", JsonDocument.Parse(registro.DetalleJson!).RootElement.GetProperty("motivo").GetString());
        // Sin movimientos nuevos, y la comparación da bien: Dux y el depósito coinciden, sin nada pendiente.
        Assert.Equal(1, await EnBase(db => db.Movimientos.CountAsync()));
        var despues = await Fila();
        Assert.Equal((0m, 0m, 0m, false), (despues.GetProperty("pendiente").GetDecimal(), despues.GetProperty("salidaSinRegistrar").GetDecimal(),
            despues.GetProperty("diferencia").GetDecimal(), despues.GetProperty("conDiferencia").GetBoolean()));
    }

    [Fact]
    public async Task Despachado_con_stock_se_registra_la_ubicacion_y_queda_despachado_por_Tienda_Nube()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "BP1027", 1);
        Cambiar(1001, "delivered");
        await Leer();
        var armador = await Persona("armador1", "armador");
        var p = await PedidoPorNumero(armador, 1);
        Assert.Equal(("Despachado", true, "delivered"), (p.GetProperty("estado").GetString(), p.GetProperty("salioSinRegistrar").GetBoolean(),
            p.GetProperty("envioTienda").GetString()));
        // Sin tomarlo: se escanea de dónde salió.
        var r = await Cuerpo(await Retirar(armador, p.GetProperty("id").GetGuid(), "P01-E01-N01", "7790000102700"));
        Assert.Equal(("Despachado", false, "Tienda Nube"), (r.GetProperty("pedido").GetProperty("estado").GetString(),
            r.GetProperty("pedido").GetProperty("salioSinRegistrar").GetBoolean(), r.GetProperty("pedido").GetProperty("despachadoPor").GetString()));
    }

    [Fact]
    public async Task Un_pedido_trabado_que_Tienda_Nube_no_modifico_se_destraba_con_la_relectura_por_Id()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer, envio: "unshipped", productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1)]);
        PedidoSimple(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "BP1027", "Paleta", 1)]);
        PedidoSimple(1003, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "PEL-3", "Pelotas", 1)]);
        await Activar();
        await Leer();
        // Con la regla anterior, el 1 entró embalado y quedó trabado; el 3 se despachó en Tienda Nube antes de publicar esto.
        // Sin cambiar la fecha de modificación: la revisión por fecha no los vuelve a pedir.
        tn.Pedidos[1003]["shipping_status"] = "shipped";
        await EnBase(async db =>
        {
            var revision = await db.RevisionesTiendaNube.SingleAsync();
            revision.RelecturaEn = DateTimeOffset.UtcNow.AddMinutes(-5);
            var trabado = new Pedido { IdTiendaNube = 1001, Numero = 1, IngresoEn = DateTimeOffset.UtcNow.AddDays(-3), Estado = EstadoPedido.PorPreparar,
                SalioSinRegistrar = true, PagoTienda = "paid", EstadoTienda = "open", EnvioTienda = "unshipped",
                CreadoEnTienda = Ayer, ModificadoEnTienda = DateTimeOffset.Parse(tn.Pedidos[1001]["updated_at"]!.GetValue<string>()) };
            trabado.Lineas.Add(new LineaPedido { IdTiendaNube = 1, Sku = "BP1027", Nombre = "Paleta", Cantidad = 1, Vigente = true,
                Estado = EstadoLinea.Emparejada, ArticuloId = articulos["BP1027"], Como = ComoSeEmparejo.Codigo });
            db.Pedidos.Add(trabado);
            await db.SaveChangesAsync();
            return 0;
        });
        await Guardar("P01-E01-N01", "PEL-3", 1);

        // La revisión por fecha no los trae: Tienda Nube no los modificó.
        tn.Recibidos.Clear();
        await Leer();
        Assert.DoesNotContain(tn.Recibidos, x => x.Ruta.EndsWith("/orders/1001"));
        Assert.True((await PedidoPorNumero(admin, 1)).GetProperty("salioSinRegistrar").GetBoolean());

        // Pasó la hora: se releen por Id los que no están despachados, de a uno.
        await EnBase(db => db.RevisionesTiendaNube.ExecuteUpdateAsync(s => s.SetProperty(r => r.RelecturaEn, DateTimeOffset.UtcNow.AddHours(-2))));
        tn.Recibidos.Clear();
        await Leer();
        Assert.Equal(["/orders/1001", "/orders/1002", "/orders/1003"], tn.Recibidos.Where(x => !x.Ruta.EndsWith("/orders")).Select(x => x.Ruta[x.Ruta.LastIndexOf("/orders", StringComparison.Ordinal)..]).Order());
        var uno = await PedidoPorNumero(admin, 1);
        Assert.Equal(("PorPreparar", false), (uno.GetProperty("estado").GetString(), uno.GetProperty("salioSinRegistrar").GetBoolean()));
        Assert.Equal(1, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == "Destrabado: embalado no es despachado")));
        var tres = await PedidoPorNumero(admin, 3);
        Assert.Equal(("Despachado", true), (tres.GetProperty("estado").GetString(), tres.GetProperty("salioSinRegistrar").GetBoolean()));

        // La próxima revisión, dentro de la hora, no vuelve a releer.
        tn.Recibidos.Clear();
        await Leer();
        Assert.DoesNotContain(tn.Recibidos, x => !x.Ruta.EndsWith("/orders"));
    }

    [Fact]
    public void Revisa_cada_2_minutos_salvo_que_se_configure_y_nunca_mas_seguido_que_30_segundos()
    {
        ServicioTiendaNube Con(Dictionary<string, string?> valores) =>
            new(null!, new ConfigurationBuilder().AddInMemoryCollection(valores).Build(), Microsoft.Extensions.Logging.Abstractions.NullLogger<ServicioTiendaNube>.Instance);
        Assert.Equal(TimeSpan.FromMinutes(2), Con([]).EntreRevisiones);
        Assert.Equal(TimeSpan.FromMinutes(5), Con(new() { ["TiendaNube:MinutosEntreRevisiones"] = "5" }).EntreRevisiones);
        Assert.Equal(TimeSpan.FromSeconds(30), Con(new() { ["TiendaNube:MinutosEntreRevisiones"] = "0.1" }).EntreRevisiones);
        Assert.Equal(TimeSpan.FromHours(1), Con([]).EntreRelecturas);
    }

    [Fact]
    public async Task Actualizar_ahora_lo_usa_quien_arma_y_no_consulta_dos_veces_seguidas()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        await Activar();
        await Leer();
        await EnBase(db => db.RevisionesTiendaNube.ExecuteUpdateAsync(s => s.SetProperty(r => r.UltimaRevisionEn, DateTimeOffset.UtcNow.AddMinutes(-1))));
        var armador = await Persona("armador1", "armador");
        var embalador = await Persona("embalador1", "embalador");
        Assert.Equal(HttpStatusCode.Forbidden, (await embalador.PostAsync("/api/pedidos/actualizar", null)).StatusCode);
        tn.Recibidos.Clear();
        var primera = await Cuerpo(await armador.PostAsync("/api/pedidos/actualizar", null));
        Assert.True(primera.GetProperty("revisado").GetBoolean());
        Assert.Equal("alDia", primera.GetProperty("tiendaNube").GetProperty("estado").GetString());
        Assert.True(primera.GetProperty("tiendaNube").GetProperty("ultimaRevision").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddSeconds(-30));
        var consultas = tn.Recibidos.Count;
        Assert.True(consultas > 0);
        var segunda = await Cuerpo(await armador.PostAsync("/api/pedidos/actualizar", null));
        Assert.False(segunda.GetProperty("revisado").GetBoolean());
        Assert.Equal(consultas, tn.Recibidos.Count);
    }

    // ——— Comparación con Dux ———

    [Fact]
    public async Task Picking_agrupado_reserva_sin_duplicar_y_asigna_atomicamente()
    {
        if (!datos.Disponible) return;
        foreach(var numero in new[]{1001,1002,1003})
            PedidoSimple(numero,Ayer,productos:[ServidorTiendaNubeFalso.Producto(1,"BP1027","Paleta",2)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01","BP1027",3);
        var a=await Persona("armador1","armador");
        var b=await Persona("armador2","armador");
        async Task<Guid> Id(int numero)=>(await PedidoPorNumero(a,numero)).GetProperty("id").GetGuid();
        var uno=await Id(1);
        var dos=await Id(2);
        var tres=await Id(3);
        var lote="/api/pedidos/lote";
        (await a.PostAsJsonAsync(lote,new {pedidos=new[]{uno,dos}})).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await b.PostAsJsonAsync(lote,new {pedidos=new[]{tres,dos}})).StatusCode);
        var operarios=await admin.GetFromJsonAsync<Dictionary<Guid,string>>("/api/pedidos/operarios");
        var operarioId=operarios!.Single(k=>k.Value=="armador2").Key;
        Assert.Equal(HttpStatusCode.Forbidden,(await a.PostAsJsonAsync(lote,new {pedidos=new[]{tres},operarioId})).StatusCode);
        (await admin.PostAsJsonAsync(lote,new {pedidos=new[]{tres},operarioId})).EnsureSuccessStatusCode();
        decimal reservadas=0;
        foreach(var n in new[]{1,2,3})
            reservadas+=(await PedidoPorNumero(a,n)).GetProperty("lineas")[0].GetProperty("ubicaciones")[0].GetProperty("reservado").GetDecimal();
        Assert.Equal(3,reservadas);
        Assert.Equal("reservado",await Motivo(await Retirar(b,tres,"P01-E01-N01","BP1027")));
        var linea=(await PedidoPorNumero(b,3)).GetProperty("lineas")[0].GetProperty("id").GetGuid();
        (await b.PostAsJsonAsync($"/api/pedidos/{tres}/faltante",new {lineaId=linea,nota="Reponer"})).EnsureSuccessStatusCode();
        (await a.PostAsync($"/api/pedidos/{uno}/soltar",null)).EnsureSuccessStatusCode();
        (await a.PostAsync($"/api/pedidos/{dos}/soltar",null)).EnsureSuccessStatusCode();
        var lectura=Guid.NewGuid();
        (await Retirar(b,tres,"P01-E01-N01","BP1027",idLectura:lectura)).EnsureSuccessStatusCode();
        Assert.Equal("lecturaRepetida",await Motivo(await Retirar(a,uno,"P01-E01-N01","BP1027",idLectura:lectura)));
        Assert.Equal(1,(await PedidoPorNumero(b,3)).GetProperty("lineas")[0].GetProperty("falta").GetDecimal());
    }

    [Fact]
    public async Task La_comparacion_suma_a_Dux_lo_pagado_que_no_salio_del_estante()
    {
        if (!datos.Disponible) return;
        // Dux ya descontó los 2 pagados de JO002 41.5 (tiene 4); en el estante están los 6.
        PedidoSimple(1001, Ayer, productos: [ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla", 2, valores: ["41.5"]), ServidorTiendaNubeFalso.Producto(2, "BP1027", "Paleta", 1)]);
        await Activar();
        await Leer();
        await Guardar("P01-E01-N01", "JO002-41.5", 6);
        await Guardar("P01-E01-N02", "CESPED", 20);
        async Task<Dictionary<string, JsonElement>> Filas(string tipo) =>
            (await admin.GetFromJsonAsync<JsonElement>($"/api/pedidos/comparacion?tipo={tipo}")).GetProperty("filas").EnumerateArray()
                .ToDictionary(f => $"{f.GetProperty("codigo").GetString()}|{f.GetProperty("talle").GetString()}|{f.GetProperty("color").GetString()}", f => f);

        var sinUbicar = await Filas("sinUbicar");
        Assert.DoesNotContain("JO002|41.5|Blanco", sinUbicar.Keys);
        Assert.Equal((3m, 1m, 4m), (sinUbicar["BP1027||"].GetProperty("dux").GetDecimal(), sinUbicar["BP1027||"].GetProperty("pendiente").GetDecimal(),
            sinUbicar["BP1027||"].GetProperty("diferencia").GetDecimal()));
        Assert.Equal(5.5m, sinUbicar["CESPED||"].GetProperty("diferencia").GetDecimal());
        Assert.DoesNotContain("ENVIO||", sinUbicar.Keys);
        // Dux en negativo: sobra lo que diga.
        Assert.Equal(-2m, (await Filas("sobrante"))["PEL-3||"].GetProperty("diferencia").GetDecimal());

        // A medio retirar, sólo cuenta lo que falta.
        var armador = await Persona("armador1", "armador");
        var id = (await PedidoPorNumero(armador, 1)).GetProperty("id").GetGuid();
        (await armador.PostAsync($"/api/pedidos/{id}/tomar", null)).EnsureSuccessStatusCode();
        (await Retirar(armador, id, "P01-E01-N01", "7790000004150")).EnsureSuccessStatusCode();
        Assert.DoesNotContain("JO002|41.5|Blanco", (await Filas("sinUbicar")).Keys);
        Assert.DoesNotContain("JO002|41.5|Blanco", (await Filas("sobrante")).Keys);
    }

    [Fact]
    public async Task Respeta_el_limite_de_pedidos_de_Tienda_Nube()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        await Conectar();
        tn.Fallar(p => p.Ruta.EndsWith("/orders"), () => ServidorTiendaNubeFalso.Limite(1500), veces: 2);
        var r = await admin.PostAsync("/api/tiendanube/diagnostico", null);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        Assert.Equal(1, (await Cuerpo(r)).GetProperty("pedidos").GetInt32());
        Assert.True(espera.Esperas.Count(e => e == TimeSpan.FromMilliseconds(1500)) >= 2);
    }

    // ——— Aplicación a medida (token directo) ———

    private static readonly string[] TokensFalsos =
        [ServidorTiendaNubeFalso.TokenAMedida, ServidorTiendaNubeFalso.TokenAMedidaNuevo, ServidorTiendaNubeFalso.TokenSinProductos, ServidorTiendaNubeFalso.TokenOtraTienda];

    /// <summary>Lo que respondió la API, para revisar después que ningún token haya vuelto.</summary>
    private readonly List<string> respuestas = [];

    private async Task<HttpResponseMessage> ConToken(HttpMethod metodo, string ruta, object cuerpo)
    {
        var r = await admin.SendAsync(new HttpRequestMessage(metodo, ruta) { Content = JsonContent.Create(cuerpo) });
        respuestas.Add(await r.Content.ReadAsStringAsync());
        return r;
    }

    private Task<HttpResponseMessage> Probar(object tienda, string token) => ConToken(HttpMethod.Post, "/api/tiendanube/token/probar", new { idTienda = tienda.ToString(), token });
    private Task<HttpResponseMessage> GuardarToken(object tienda, string token) => ConToken(HttpMethod.Put, "/api/tiendanube/token", new { idTienda = tienda.ToString(), token });

    private async Task<JsonElement> Vista()
    {
        var texto = await admin.GetStringAsync("/api/tiendanube");
        respuestas.Add(texto);
        return JsonDocument.Parse(texto).RootElement.Clone();
    }

    private static async Task<string> Titulo(HttpResponseMessage r) => (await Cuerpo(r)).GetProperty("title").GetString()!;

    [Fact]
    public async Task El_token_a_medida_se_prueba_antes_de_guardarlo_y_nunca_vuelve()
    {
        if (!datos.Disponible) return;
        var armador = await Persona("armador1", "armador");
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PostAsJsonAsync("/api/tiendanube/token/probar",
            new { idTienda = "4242", token = ServidorTiendaNubeFalso.TokenAMedida })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await Probar("tienda", ServidorTiendaNubeFalso.TokenAMedida)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Probar(4242, "corto")).StatusCode);

        // Inválido o revocado.
        var r = await Probar(4242, "token-a-medida-que-no-existe-0000");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Contains("rechazó el token", await Titulo(r));
        // El de otra tienda con nuestro número: Tienda Nube lo rechaza.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Probar(4242, ServidorTiendaNubeFalso.TokenOtraTienda)).StatusCode);

        // Sin el permiso de productos: dice cuál falta.
        r = await Probar(4242, ServidorTiendaNubeFalso.TokenSinProductos);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var falta = await Cuerpo(r);
        Assert.Contains("«lectura de productos» (read_products)", falta.GetProperty("title").GetString());
        Assert.Equal("read_products", Assert.Single(falta.GetProperty("faltan").EnumerateArray()).GetProperty("alcance").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await GuardarToken(4242, ServidorTiendaNubeFalso.TokenSinProductos)).StatusCode);
        Assert.Null(await EnBase(db => db.ConexionesTiendaNube.AsNoTracking().SingleOrDefaultAsync()));

        // El bueno: lee la tienda, un pedido y un producto, y muestra el nombre. Probar no guarda nada.
        tn.Recibidos.Clear();
        r = await Probar(4242, ServidorTiendaNubeFalso.TokenAMedida);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(ServidorTiendaNubeFalso.NombreTienda, (await Cuerpo(r)).GetProperty("nombre").GetString());
        Assert.Equal(new[] { "/2025-03/4242/store", "/2025-03/4242/orders", "/2025-03/4242/products" }, tn.Recibidos.Select(x => x.Ruta));
        Assert.All(tn.Recibidos, x => Assert.Equal($"Bearer {ServidorTiendaNubeFalso.TokenAMedida}", x.Token));
        Assert.Null(await EnBase(db => db.ConexionesTiendaNube.AsNoTracking().SingleOrDefaultAsync()));

        r = await GuardarToken(4242, ServidorTiendaNubeFalso.TokenAMedida);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.False((await Cuerpo(r)).GetProperty("reemplazo").GetBoolean());
        var v = await Vista();
        Assert.Equal(("AMedida", ServidorTiendaNubeFalso.NombreTienda, 4242L), (v.GetProperty("modo").GetString(), v.GetProperty("nombreTienda").GetString(), v.GetProperty("idTienda").GetInt64()));
        Assert.Equal(ServidorTiendaNubeFalso.TokenAMedida[^4..], v.GetProperty("token").GetString());
        Assert.Null(v.GetProperty("idAplicacion").GetString());

        // Otra tienda: frena y avisa, sin tocar lo guardado.
        r = await GuardarToken(ServidorTiendaNubeFalso.OtraTienda, ServidorTiendaNubeFalso.TokenOtraTienda);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("MoroRack está conectado a Empire de pruebas 4242", await Titulo(r));
        Assert.Equal(HttpStatusCode.Conflict, (await Probar(ServidorTiendaNubeFalso.OtraTienda, ServidorTiendaNubeFalso.TokenOtraTienda)).StatusCode);
        Assert.Equal(4242, (await Vista()).GetProperty("idTienda").GetInt64());

        // Cifrado en la base; ni en las respuestas ni en la auditoría.
        var (conexion, auditoria) = await EnBase(async db => (await db.ConexionesTiendaNube.AsNoTracking().SingleAsync(),
            string.Join("\n", await db.RegistrosAuditoria.Select(x => x.DetalleJson).ToListAsync())));
        Assert.NotNull(conexion.TokenCifrado);
        Assert.DoesNotContain(ServidorTiendaNubeFalso.TokenAMedida, conexion.TokenCifrado);
        Assert.Contains("NombreTienda", auditoria);
        foreach (var token in TokensFalsos)
        {
            Assert.DoesNotContain(token, auditoria);
            Assert.All(respuestas, texto => Assert.DoesNotContain(token, texto));
        }
    }

    [Fact]
    public async Task Con_aplicacion_a_medida_no_hay_webhooks_y_el_token_se_reemplaza_sin_perder_nada()
    {
        if (!datos.Disponible) return;
        // Aun con dirección pública, sin Client Secret no se dan de alta webhooks.
        api.Services.GetRequiredService<IConfiguration>()["TiendaNube:UrlPublica"] = "https://mororack.ejemplo.com";
        PedidoSimple(1001, Ayer);
        (await GuardarToken(4242, ServidorTiendaNubeFalso.TokenAMedida)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync("/api/tiendanube/activa", new { activa = true })).StatusCode);
        (await admin.PostAsync("/api/tiendanube/diagnostico", null)).EnsureSuccessStatusCode();
        var r = await admin.PutAsJsonAsync("/api/tiendanube/activa", new { activa = true });
        Assert.Equal(0, (await Cuerpo(r)).GetProperty("webhooks").GetInt32());
        Assert.Empty(tn.Webhooks);
        Assert.DoesNotContain(tn.Recibidos, x => x.Ruta.Contains("webhooks"));

        // La revisión es la fuente.
        Assert.Equal(1, (await Leer())!.Nuevos);
        var v = await Vista();
        Assert.False(v.GetProperty("atrasada").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, v.GetProperty("revision").GetProperty("ultimaExitosaEn").ValueKind);
        // Lo que llegue como webhook no se toma en cuenta.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook("/api/tiendanube/webhooks", """{"store_id":4242,"event":"order/updated","id":1001}""")).StatusCode);

        // Más de 15 minutos sin una revisión exitosa: avisa.
        await EnBase(db => db.RevisionesTiendaNube.ExecuteUpdateAsync(s => s.SetProperty(x => x.UltimaExitosaEn, DateTimeOffset.UtcNow.AddMinutes(-20))));
        Assert.True((await Vista()).GetProperty("atrasada").GetBoolean());

        // Lo revocan: la revisión avisa que hay que cargar uno nuevo.
        var lineas = await EnBase(db => db.LineasPedido.AsNoTracking().OrderBy(l => l.Sku).Select(l => new { l.Id, l.ArticuloId, l.Estado }).ToListAsync());
        var cargaInicial = await EnBase(db => db.RevisionesTiendaNube.AsNoTracking().Select(x => x.CargaInicialEn).SingleAsync());
        tn.Tokens.Remove(ServidorTiendaNubeFalso.TokenAMedida);
        var ex = await Assert.ThrowsAsync<TiendaNubeException>(Leer);
        Assert.Equal(TipoErrorTiendaNube.NoAutorizado, ex.Tipo);
        v = await Vista();
        Assert.Contains("Cargá uno nuevo", v.GetProperty("revision").GetProperty("ultimoError").GetString());
        Assert.True(v.GetProperty("activa").GetBoolean());

        // El nuevo de la misma tienda reemplaza al anterior: quedan los pedidos, lo emparejado, la revisión y la lectura activa.
        r = await GuardarToken(4242, ServidorTiendaNubeFalso.TokenAMedidaNuevo);
        var g = await Cuerpo(r);
        Assert.True(g.GetProperty("reemplazo").GetBoolean());
        Assert.True(g.GetProperty("activa").GetBoolean());
        v = await Vista();
        Assert.True(v.GetProperty("diagnostico").GetProperty("vigente").GetBoolean());
        Assert.Equal(ServidorTiendaNubeFalso.TokenAMedidaNuevo[^4..], v.GetProperty("token").GetString());
        tn.Pedidos[1001]["updated_at"] = ServidorTiendaNubeFalso.Fecha(DateTimeOffset.UtcNow);
        var segunda = await Leer();
        Assert.False(segunda!.CargaInicial);
        Assert.Equal((0, 1), (segunda.Nuevos, segunda.Actualizados));
        Assert.Equal(1, await EnBase(db => db.Pedidos.CountAsync()));
        Assert.Equal(cargaInicial, await EnBase(db => db.RevisionesTiendaNube.AsNoTracking().Select(x => x.CargaInicialEn).SingleAsync()));
        Assert.Equal(lineas.Select(l => (l.Id, l.ArticuloId, l.Estado)),
            (await EnBase(db => db.LineasPedido.AsNoTracking().OrderBy(l => l.Sku).Select(l => new { l.Id, l.ArticuloId, l.Estado }).ToListAsync())).Select(l => (l.Id, l.ArticuloId, l.Estado)));
        v = await Vista();
        Assert.Equal(JsonValueKind.Null, v.GetProperty("revision").GetProperty("ultimoError").ValueKind);
        Assert.False(v.GetProperty("atrasada").GetBoolean());
        Assert.All(tn.Recibidos.TakeLast(2), x => Assert.Equal($"Bearer {ServidorTiendaNubeFalso.TokenAMedidaNuevo}", x.Token));
        foreach (var token in TokensFalsos) Assert.All(respuestas, texto => Assert.DoesNotContain(token, texto));
    }

    [Fact]
    public async Task Con_OAuth_bloqueada_por_la_lista_de_IP_muestra_la_IP_y_no_reintenta()
    {
        if (!datos.Disponible) return;
        PedidoSimple(1001, Ayer);
        await Activar();
        tn.IpBloqueada = "203.0.113.7";
        tn.Recibidos.Clear();
        espera.Esperas.Clear();
        var ex = await Assert.ThrowsAsync<TiendaNubeException>(Leer);
        Assert.Equal((TipoErrorTiendaNube.IpBloqueada, "203.0.113.7"), (ex.Tipo, ex.Ip));
        Assert.Single(tn.Recibidos);
        Assert.Empty(espera.Esperas);
        var v = await Vista();
        Assert.Contains("203.0.113.7", v.GetProperty("revision").GetProperty("ultimoError").GetString());
        // Se pausa: el servicio no vuelve a intentar cada 5 minutos.
        Assert.False(v.GetProperty("activa").GetBoolean());
        Assert.Null(await Leer());

        var r = await admin.PostAsync("/api/tiendanube/diagnostico", null);
        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        Assert.Contains("la IP 203.0.113.7", await Titulo(r));

        // Una IP con caracteres raros no llega a la pantalla.
        tn.IpBloqueada = "<script>";
        r = await admin.PostAsync("/api/tiendanube/diagnostico", null);
        Assert.DoesNotContain("<script>", await Titulo(r));
    }

    // ——— Fotos ———

    private static JsonObject ProductoConFotos(long id, (long Id, string Src, int Posicion)[] imagenes, params (long Id, long? Imagen)[] variantes) => new()
    {
        ["id"] = id,
        ["images"] = new JsonArray(imagenes.Select(i => (JsonNode)new JsonObject { ["id"] = i.Id, ["product_id"] = id, ["src"] = i.Src, ["position"] = i.Posicion }).ToArray()),
        ["variants"] = new JsonArray(variantes.Select(v => (JsonNode)new JsonObject { ["id"] = v.Id, ["product_id"] = id, ["image_id"] = v.Imagen }).ToArray()),
    };

    private async Task<Dictionary<string, string>> FotosDelPedido(long numero)
    {
        var p = await PedidoPorNumero(admin, numero);
        var fotos = await admin.GetFromJsonAsync<Dictionary<Guid, string>>($"/api/fotos/pedido/{p.GetProperty("id").GetGuid()}");
        return p.GetProperty("lineas").EnumerateArray().Where(l => fotos!.ContainsKey(l.GetProperty("id").GetGuid()))
            .ToDictionary(l => l.GetProperty("sku").GetString()!, l => fotos![l.GetProperty("id").GetGuid()]);
    }

    private async Task<string?> FotoDe(string articulo) =>
        (await admin.GetFromJsonAsync<JsonElement>($"/api/fotos/articulo/{articulos[articulo]}")).GetProperty("url").GetString();

    private List<PedidoTn> ConsultasDeFotos() { lock (tn.Recibidos) return tn.Recibidos.Where(x => x.Ruta.EndsWith("/products") && x.Consulta.ContainsKey("ids")).ToList(); }

    private Task Envejecer() => EnBase(db => db.FotosTiendaNube.ExecuteUpdateAsync(s => s.SetProperty(f => f.ActualizadaEn, DateTimeOffset.UtcNow.AddDays(-2))));

    [Fact]
    public async Task La_foto_es_la_de_la_variante_o_la_del_producto_y_se_actualiza_una_vez_por_dia()
    {
        if (!datos.Disponible) return;
        tn.Productos[10] = ProductoConFotos(10, [(1, "https://cdn.prueba/p10-principal.jpg", 1), (2, "https://cdn.prueba/p10-blanco.jpg", 2)], (5001, 2), (5009, null));
        tn.Productos[20] = ProductoConFotos(20, [(3, "https://cdn.prueba/p20.jpg", 1)], (5002, null));
        PedidoSimple(1001, Ayer);
        await Activar();
        await Leer();

        Assert.Equal(new Dictionary<string, string> { ["JO002"] = "https://cdn.prueba/p10-blanco.jpg", ["BP1027"] = "https://cdn.prueba/p20.jpg" }, await FotosDelPedido(1));
        var consulta = Assert.Single(ConsultasDeFotos());
        Assert.Equal("10,20", consulta.Consulta["ids"]);
        Assert.Equal("id,images,variants", consulta.Consulta["fields"]);
        // Sólo se guarda la dirección: la variante sin foto propia lleva la principal.
        Assert.Equal("https://cdn.prueba/p10-principal.jpg", await EnBase(db => db.FotosTiendaNube.Where(f => f.IdVariante == 5009).Select(f => f.Url).SingleAsync()));
        Assert.Equal("https://cdn.prueba/p10-blanco.jpg", await FotoDe("JO002-41.5"));
        Assert.Equal("https://cdn.prueba/p20.jpg", await FotoDe("BP1027"));
        Assert.Null(await FotoDe("BP1028"));

        // Dentro del día no se vuelve a consultar.
        await Leer();
        Assert.Single(ConsultasDeFotos());

        // Pasado el día, sí: cambió la foto y otro producto ya no está en Tienda Nube.
        tn.Productos[10]["images"]![1]!["src"] = "https://cdn.prueba/p10-blanco-nueva.jpg";
        tn.Productos.Remove(20);
        await Envejecer();
        await Leer();
        Assert.Equal(2, ConsultasDeFotos().Count);
        Assert.Equal(new Dictionary<string, string> { ["JO002"] = "https://cdn.prueba/p10-blanco-nueva.jpg" }, await FotosDelPedido(1));
        Assert.Null(await FotoDe("BP1027"));
    }

    [Fact]
    public async Task Sin_foto_si_el_emparejado_es_dudoso()
    {
        if (!datos.Disponible) return;
        tn.Productos[10] = ProductoConFotos(10, [(1, "https://cdn.prueba/p10.jpg", 1)], (5001, null));
        tn.Productos[20] = ProductoConFotos(20, [(3, "https://cdn.prueba/p20.jpg", 1)], (5002, null));
        tn.Productos[30] = ProductoConFotos(30, [(4, "https://cdn.prueba/p30-otra-paleta.jpg", 1)], (5003, null));
        PedidoSimple(1001, Ayer);
        // Otro producto de Tienda Nube, con otra foto, que también da con BP1027.
        tn.Pedido(1002, Ayer, productos: [ServidorTiendaNubeFalso.Producto(3, "BP1027", "Paleta otra", 1, variante: 5003)]);
        await Activar();
        await Leer();

        Assert.Equal("https://cdn.prueba/p30-otra-paleta.jpg", (await FotosDelPedido(2))["BP1027"]);
        Assert.Null(await FotoDe("BP1027"));
        Assert.Equal("https://cdn.prueba/p10.jpg", await FotoDe("JO002-41.5"));

        // Si la misma variante de Tienda Nube quedó elegida para otro artículo, tampoco.
        await EnBase(async db =>
        {
            db.EleccionesVariante.Add(new EleccionVariante { IdVariante = 5001, ArticuloId = articulos["JO002-42"], Usuario = "admin", FechaHora = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync();
        });
        Assert.Null(await FotoDe("JO002-41.5"));
    }

    [Fact]
    public async Task Si_Tienda_Nube_falla_con_las_fotos_la_lectura_de_pedidos_sigue()
    {
        if (!datos.Disponible) return;
        tn.Productos[10] = ProductoConFotos(10, [(1, "https://cdn.prueba/p10.jpg", 1)], (5001, null));
        tn.Fallar(p => p.Ruta.EndsWith("/products") && p.Consulta.ContainsKey("ids"), () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), veces: 20);
        PedidoSimple(1001, Ayer);
        await Activar();
        var resumen = await Leer();
        Assert.Equal(1, resumen!.Nuevos);
        Assert.Empty(await FotosDelPedido(1));
        Assert.Equal(0, await EnBase(db => db.FotosTiendaNube.CountAsync()));
    }

    [Theory]
    [InlineData("https://cdn.prueba/a.jpg", "https://cdn.prueba/a.jpg")]
    [InlineData("//cdn.prueba/a.jpg", "https://cdn.prueba/a.jpg")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("data:image/png;base64,AAAA", null)]
    [InlineData("a.jpg", null)]
    [InlineData("", null)]
    public void Solo_se_aceptan_direcciones_http_o_https(string src, string? esperada) => Assert.Equal(esperada, FotosTiendaNube.Valida(src));
}
