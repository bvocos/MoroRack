using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Api.Features.Productos;
using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests.Dux;

/// <summary>«Contar todo», el ajuste interno y los ajustes en Dux, contra el Dux falso (nunca contra un Dux real).</summary>
public sealed class AjustesDuxTests : IAsyncLifetime
{
    private const string Provisoria = "Provisoria-123";
    private static readonly Guid Sector = Guid.Parse("00000000-0000-0000-0000-00000000a001");
    private readonly BasePrueba datos = new();
    private readonly ServidorDuxFalso dux = new();
    private ApiPrueba api = null!;
    private HttpClient admin = null!;
    private List<Guid> lugares = [];

    public async Task InitializeAsync()
    {
        await datos.InitializeAsync();
        if (!datos.Disponible) return;
        api = new ApiPrueba(datos.Conexion, servicios: s =>
        {
            s.AddHttpClient<DuxCliente>().ConfigurePrimaryHttpMessageHandler(() => dux);
            s.AddSingleton<EsperaDux>(new EsperaRegistrada());
        });
        admin = await api.Sesion("admin");
        var version = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("version").GetInt32();
        var plano = new
        {
            version, confirmarReimpresion = true,
            plano = new { nombre = "Depósito", ancho = 20, largo = 12, alto = 4, croquisEscala = 0.02, croquisX = 0, croquisY = 0, croquisOpacidad = 0.5 },
            sectores = new[] { new { id = Sector, nombre = "General", color = "#2e7d32", x = 5, y = 5, ancho = 6, largo = 4, rotacion = 0 } },
            estanterias = new[]
            {
                new { id = Guid.NewGuid(), pasillo = 1, numero = 1, x = 3.5, y = 2, rotacion = 0, ancho = 1.7, alto = 1.8, profundidad = 0.6, niveles = 3, posicionesPorNivel = 1, sectorId = Sector },
            },
            zonas = Array.Empty<object>(),
        };
        var r = await admin.PutAsJsonAsync("/api/deposito", plano);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        lugares = (await admin.GetFromJsonAsync<JsonElement[]>("/api/deposito/ubicaciones"))!
            .OrderBy(u => u.GetProperty("codigo").GetString(), StringComparer.Ordinal).Select(u => u.GetProperty("id").GetGuid()).ToList();

        dux.Items.Add(ServidorDuxFalso.Item("PAL", 100, 10, "Paleta Contada"));
        dux.Items.Add(ServidorDuxFalso.ItemConDetalles("REM", 100, (11, "M", "Negro", 4, "7790011"), (12, "L", "Negro", 6, "7790012")));
        (await admin.PutAsJsonAsync("/api/dux/token", new { token = ServidorDuxFalso.TokenDePrueba })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/dux", new { idDeposito = 1, activa = true, frecuenciaMinutos = 10 })).EnsureSuccessStatusCode();
        await api.Services.GetRequiredService<ServicioDux>().EnCurso;
    }

    public async Task DisposeAsync()
    {
        if (!datos.Disponible) return;
        await api.Services.GetRequiredService<ServicioDux>().EnCurso;
        await api.DisposeAsync();
        await datos.DisposeAsync();
    }

    // ——— Ayudas ———

    private async Task<T> EnBase<T>(Func<AppDbContext, Task<T>> consulta)
    {
        await using var alcance = api.Services.CreateAsyncScope();
        return await consulta(alcance.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<Guid> Id(string codigo, string? talle = null) => await EnBase(db =>
        db.Articulos.Where(a => a.Codigo == codigo && a.Talle == talle).Select(a => a.Id).SingleAsync());

    private async Task Guardar(int lugar, Guid articulo, decimal cantidad)
    {
        var r = await admin.PostAsJsonAsync("/api/stock/movimientos", new { articuloId = articulo, cantidad, haciaId = lugares[lugar] });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    private async Task<decimal> Saldo(int lugar, Guid articulo) => await EnBase(async db =>
        (await db.Movimientos.Where(m => m.ArticuloId == articulo && m.HaciaId == lugares[lugar]).SumAsync(m => (decimal?)m.Cantidad) ?? 0)
        - (await db.Movimientos.Where(m => m.ArticuloId == articulo && m.DesdeId == lugares[lugar]).SumAsync(m => (decimal?)m.Cantidad) ?? 0));

    /// <param name="duxVisto">Lo que mostró la pantalla de Dux al abrir el conteo (por defecto, lo que devuelve al abrirlo).</param>
    private async Task<HttpResponseMessage> Contar(Guid articulo, (int Lugar, decimal Cantidad)[] conteo, decimal? local = null, bool completo = true, HttpClient? quien = null,
        decimal vendidas = 0, decimal? duxVisto = null)
    {
        quien ??= admin;
        var ver = await quien.GetFromJsonAsync<JsonElement>($"/api/stock/contar-todo/{articulo}");
        var visto = duxVisto ?? (ver.GetProperty("stockDux").ValueKind == JsonValueKind.Number ? ver.GetProperty("stockDux").GetDecimal() : null);
        return await quien.PostAsJsonAsync("/api/stock/contar-todo", new
        {
            articuloId = articulo, revision = ver.GetProperty("revision").GetInt64(), idLectura = Guid.NewGuid(),
            ubicaciones = conteo.Select(c => new { ubicacionId = lugares[c.Lugar], cantidad = c.Cantidad }), local, completo,
            vendidasSinSalir = vendidas, stockDuxVisto = visto,
        });
    }

    private async Task<JsonElement> ContarBien(Guid articulo, (int Lugar, decimal Cantidad)[] conteo, decimal? local = null, decimal vendidas = 0, decimal? duxVisto = null)
    {
        var r = await Contar(articulo, conteo, local, vendidas: vendidas, duxVisto: duxVisto);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Guid IdAjuste(JsonElement conteo) => conteo.GetProperty("ajuste").GetProperty("id").GetGuid();

    /// <summary>Aprueba después de una revisión de Tienda Nube que terminó bien (sin ella no se aprueba).</summary>
    private async Task<JsonElement> Aprobar(Guid id, HttpClient? quien = null)
    {
        await TiendaNubeRevisada();
        return await AprobarSinRevisar(id, quien);
    }

    private async Task<JsonElement> AprobarSinRevisar(Guid id, HttpClient? quien = null) =>
        (await (await (quien ?? admin).PostAsJsonAsync("/api/dux/ajustes/aprobar", new { ids = new[] { id } })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("resultados")[0];

    private async Task<JsonElement> Reintentar(Guid id) =>
        (await (await admin.PostAsJsonAsync("/api/dux/ajustes/reintentar", new { ids = new[] { id } })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("resultados")[0];

    private Task TiendaNubeRevisada() => EnBase(db => db.Database.ExecuteSqlInterpolatedAsync(
        $"INSERT INTO \"RevisionesTiendaNube\" (\"Id\", \"UltimaRevisionEn\", \"UltimaExitosaEn\") VALUES ({RevisionTiendaNube.IdUnico}, now(), now()) ON CONFLICT (\"Id\") DO UPDATE SET \"UltimaRevisionEn\" = now(), \"UltimaExitosaEn\" = now()"));

    private async Task<JsonElement> FilaDeLista(Guid id)
    {
        var lista = await admin.GetFromJsonAsync<JsonElement>("/api/dux/ajustes");
        return lista.GetProperty("ajustes").EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == id);
    }

    /// <summary>Espera (sin demora fija) a que el ajuste cumpla la condición, hasta 15 segundos.</summary>
    private async Task<AjusteDux> Esperar(Guid id, Func<AjusteDux, bool> condicion)
    {
        var hasta = DateTimeOffset.UtcNow.AddSeconds(15);
        while (true)
        {
            var a = await Ajuste(id);
            if (condicion(a) || DateTimeOffset.UtcNow > hasta) return a;
            await Task.Delay(25);
        }
    }

    /// <summary>Como si el proceso se hubiera cortado entre tomar el ajuste y mandarlo: queda en Enviando, sin EnviadoEn.</summary>
    private Task Trabar(Guid id) => EnBase(db => db.Database.ExecuteSqlInterpolatedAsync(
        $"UPDATE \"AjustesDux\" SET \"Estado\" = 'Enviando', \"EnviadoEn\" = NULL, \"AprobadoEn\" = now() - interval '1 hour' WHERE \"Id\" = {id}"));

    private Task PedidoSinEmparejar(long numero) => EnBase(async db =>
    {
        db.Pedidos.Add(new Pedido
        {
            IdTiendaNube = 900000 + numero, Numero = numero, CreadoEnTienda = DateTimeOffset.UtcNow, PagadoEn = DateTimeOffset.UtcNow, ModificadoEnTienda = DateTimeOffset.UtcNow,
            EstadoTienda = "open", PagoTienda = "paid", EnvioTienda = "unpacked", IngresoEn = DateTimeOffset.UtcNow, Estado = EstadoPedido.PorPreparar,
            Lineas = [new LineaPedido { IdTiendaNube = numero * 10, Nombre = "Algo sin emparejar", Sku = "NO-ESTA", Cantidad = 1, Estado = EstadoLinea.SinEmparejar }],
        });
        return await db.SaveChangesAsync();
    });

    private Task<AjusteDux> Ajuste(Guid id) => EnBase(db => db.AjustesDux.AsNoTracking().SingleAsync(a => a.Id == id));

    private async Task Modo(string modo)
    {
        var r = await admin.PutAsJsonAsync("/api/dux/ajustes/configuracion", new { modo, idSucursal = 1, sucursal = "Casa central", idPersonal = 7, personal = "Bruno Depósito", confirmar = true });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    private async Task<HttpClient> Persona(string usuario, string perfil)
    {
        var r = await admin.PostAsJsonAsync("/api/usuarios", new { nombre = usuario, nombreUsuario = usuario, password = Provisoria, perfil, activo = true, ajustes = new { } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return await api.Sesion(usuario, Provisoria);
    }

    private async Task PedidoPagado(Guid articulo, decimal cantidad, long numero)
    {
        await EnBase(async db =>
        {
            db.Pedidos.Add(new Pedido
            {
                IdTiendaNube = 900000 + numero, Numero = numero, CreadoEnTienda = DateTimeOffset.UtcNow, PagadoEn = DateTimeOffset.UtcNow, ModificadoEnTienda = DateTimeOffset.UtcNow,
                EstadoTienda = "open", PagoTienda = "paid", EnvioTienda = "unpacked", IngresoEn = DateTimeOffset.UtcNow, Estado = EstadoPedido.PorPreparar,
                Lineas = [new LineaPedido { IdTiendaNube = numero * 10, Nombre = "Paleta Contada", Sku = "PAL", Cantidad = cantidad, Estado = EstadoLinea.Emparejada, Como = ComoSeEmparejo.Codigo, ArticuloId = articulo }],
            });
            return await db.SaveChangesAsync();
        });
    }

    // ——— Contar ———

    [Fact]
    public async Task Con_variantes_el_ajuste_interno_corrige_cada_estante_y_en_Simulacion_no_sale_nada()
    {
        if (!datos.Disponible) return;
        var m = await Id("REM", "M");
        await Guardar(0, m, 3);
        await Guardar(1, m, 1);
        var conteo = await ContarBien(m, [(0, 3), (1, 0), (2, 2)]);

        // Estantes: el 2 quedó en 0 y el 3 en 2, con movimientos «Ajuste»; nada se editó.
        Assert.Equal((3m, 0m, 2m), (await Saldo(0, m), await Saldo(1, m), await Saldo(2, m)));
        var ajustes = await EnBase(db => db.Movimientos.Where(x => x.ArticuloId == m && x.Motivo == MotivoMovimiento.Ajuste).OrderBy(x => x.Id).ToListAsync());
        Assert.Equal([(lugares[1], (Guid?)null, 1m), (null, lugares[2], 2m)], ajustes.Select(x => (x.DesdeId, x.HaciaId, x.Cantidad)).Select(t => ((Guid?)t.DesdeId, t.HaciaId, t.Cantidad)).ToList());
        // Cada ubicación queda como un conteo físico (los de la carga progresiva).
        Assert.Equal(3, await EnBase(db => db.RegistrosAuditoria.CountAsync(r => r.Accion == "Conteo físico" && r.EntidadId == m.ToString())));
        // Un ajuste no se deshace.
        var r = await admin.PostAsync($"/api/stock/movimientos/{ajustes[0].Id}/deshacer", null);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);

        // Dux: 4 de la variante M (id_det_item 11); contado 5 → +1.
        Assert.Equal((4m, 0m, 1m), (conteo.GetProperty("stockDux").GetDecimal(), conteo.GetProperty("pendiente").GetDecimal(), conteo.GetProperty("diferencia").GetDecimal()));
        var id = IdAjuste(conteo);
        var a = await Ajuste(id);
        Assert.Equal(("REM", (long?)11, 1m, EstadoAjusteDux.Pendiente), (a.CodItem, a.IdDetItem, a.Diferencia, a.Estado));
        Assert.StartsWith("MORORACK-AJ-", a.CodExterno);

        var resultado = await Aprobar(id);
        Assert.Equal("Simulado", resultado.GetProperty("estado").GetString());
        Assert.Contains("INGRESO de 1", resultado.GetProperty("mensaje").GetString());
        Assert.Empty(dux.Posts);
        Assert.Equal(4m, dux.StockDe("REM", 11));
    }

    [Fact]
    public async Task Un_conteo_incompleto_o_sin_todas_las_ubicaciones_no_genera_nada()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 6);
        await Guardar(1, pal, 4);
        var r = await Contar(pal, [(0, 6), (1, 4)], completo: false);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("incompleto", await r.Content.ReadAsStringAsync());
        r = await Contar(pal, [(0, 6)]);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("faltanUbicaciones", await r.Content.ReadAsStringAsync());
        Assert.Equal(0, await EnBase(db => db.ConteosTotales.CountAsync()));
        Assert.Equal(0, await EnBase(db => db.AjustesDux.CountAsync()));
        Assert.Equal(0, await EnBase(db => db.Movimientos.CountAsync(x => x.Motivo == MotivoMovimiento.Ajuste)));
    }

    [Fact]
    public async Task Marcado_Local_pide_lo_del_local_y_lo_suma()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 6);
        (await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { pal }, enLocal = true })).EnsureSuccessStatusCode();
        var r = await Contar(pal, [(0, 6)]);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        // Depósito 6 + local 3 = 9; Dux 10 → −1, un EGRESO.
        var conteo = await ContarBien(pal, [(0, 6)], local: 3);
        Assert.Equal(-1m, conteo.GetProperty("diferencia").GetDecimal());
        Assert.Equal(3m, conteo.GetProperty("contadoLocal").GetDecimal());
        var lista = await admin.GetFromJsonAsync<JsonElement>("/api/dux/ajustes");
        var fila = lista.GetProperty("ajustes")[0];
        Assert.Equal(("EGRESO", 1m, 9m, 10m), (fila.GetProperty("tipo").GetString(), fila.GetProperty("cantidad").GetDecimal(), fila.GetProperty("contado").GetDecimal(), fila.GetProperty("dux").GetDecimal()));
    }

    [Fact]
    public async Task Lo_pagado_sin_retirar_cuenta_y_si_cambia_antes_de_aprobar_se_cuenta_de_nuevo()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 12);
        await PedidoPagado(pal, 2, 501);
        // Dux ya descontó los 2 pagados: 12 contados = 10 + 2. Sin diferencia, sin ajuste.
        var conteo = await ContarBien(pal, [(0, 12)]);
        Assert.Equal((2m, 0m), (conteo.GetProperty("pendiente").GetDecimal(), conteo.GetProperty("diferencia").GetDecimal()));
        Assert.Equal(JsonValueKind.Null, conteo.GetProperty("ajuste").ValueKind);

        conteo = await ContarBien(pal, [(0, 13)]);
        Assert.Equal(1m, conteo.GetProperty("diferencia").GetDecimal());
        await PedidoPagado(pal, 1, 502);
        var resultado = await Aprobar(IdAjuste(conteo));
        Assert.Equal("ContarDeNuevo", resultado.GetProperty("estado").GetString());
        Assert.Contains("pagado sin retirar", resultado.GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task Sin_stock_informado_por_Dux_no_se_calcula()
    {
        if (!datos.Disponible) return;
        dux.Poner(new ItemFalso("SINDATO", "Sin dato", 21, [new PrecioFalso(1, "Lista general", 100)], [new StockFalso(2, "Showroom", 3)]));
        await (await admin.PostAsJsonAsync("/api/dux/sincronizar", new { aceptarFaltantes = false })).Content.ReadAsStringAsync();
        await api.Services.GetRequiredService<ServicioDux>().EnCurso;
        var id = await Id("SINDATO");
        await Guardar(0, id, 2);
        var conteo = await ContarBien(id, [(0, 2)]);
        Assert.Equal(JsonValueKind.Null, conteo.GetProperty("diferencia").ValueKind);
        Assert.Equal(JsonValueKind.Null, conteo.GetProperty("ajuste").ValueKind);
        Assert.False(string.IsNullOrEmpty(conteo.GetProperty("sinDux").GetString()));
    }

    // ——— Antes de mandar ———

    [Fact]
    public async Task Una_venta_o_un_movimiento_en_Dux_despues_del_conteo_o_un_conteo_viejo_piden_contar_de_nuevo()
    {
        if (!datos.Disponible) return;
        await Modo("Activo");
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);

        // Venta en Dux entre el conteo y la aprobación.
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        dux.CambiarStock("PAL", null, -1);
        var r = await Aprobar(id);
        Assert.Equal("ContarDeNuevo", r.GetProperty("estado").GetString());
        Assert.Contains("stock de Dux cambió", r.GetProperty("mensaje").GetString());

        // Un ingreso y un egreso en Dux que se compensan: el stock no cambia, pero hay movimientos posteriores.
        id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        dux.CargarMovimiento("PAL", null, "INGRESO", 2);
        dux.CargarMovimiento("PAL", null, "EGRESO", 2);
        r = await Aprobar(id);
        Assert.Equal("ContarDeNuevo", r.GetProperty("estado").GetString());
        Assert.Contains("posterior al conteo", r.GetProperty("mensaje").GetString());

        // Un conteo de más de 24 horas.
        id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        // Se atrasan todos los conteos del producto, sin cambiar el orden: sigue siendo el último.
        await EnBase(db => db.ConteosTotales.Where(c => c.ArticuloId == pal).ExecuteUpdateAsync(s => s.SetProperty(c => c.FechaHora, c => c.FechaHora.AddHours(-25))));
        r = await Aprobar(id);
        Assert.Contains("más de 24 horas", r.GetProperty("mensaje").GetString());
        Assert.Empty(dux.Posts);
    }

    // ——— Mandar ———

    [Fact]
    public async Task En_Activo_manda_la_diferencia_con_la_variante_y_verifica_releyendo_Dux()
    {
        if (!datos.Disponible) return;
        await Modo("Activo");
        var l = await Id("REM", "L");
        await Guardar(0, l, 4);
        var id = IdAjuste(await ContarBien(l, [(0, 4)]));
        var r = await Aprobar(id);
        Assert.Equal("Verificado", r.GetProperty("estado").GetString());
        var post = Assert.Single(dux.Posts);
        var cuerpo = JsonNode.Parse(post.Cuerpo!)!;
        var a = await Ajuste(id);
        Assert.Equal((1L, 1L, 7L, a.CodExterno), (cuerpo["id_sucursal"]!.GetValue<long>(), cuerpo["id_deposito"]!.GetValue<long>(), cuerpo["id_personal"]!.GetValue<long>(), cuerpo["cod_externo"]!.GetValue<string>()));
        var item = Assert.Single(cuerpo["items"]!.AsArray())!;
        // La diferencia (6 en Dux, 4 contados), nunca el total.
        Assert.Equal(("REM", 12L, "EGRESO", 2m), (item["cod_item"]!.GetValue<string>(), item["id_det_item"]!.GetValue<long>(), item["tipo"]!.GetValue<string>(), item["cantidad"]!.GetValue<decimal>()));
        Assert.Equal(4m, dux.StockDe("REM", 12));
        Assert.Equal((4m, 4m), (a.StockEsperado, a.StockVerificado));
        Assert.NotNull(a.IdIngresoEgreso);
        // El cambio de modo quedó en la auditoría.
        Assert.True(await EnBase(db => db.RegistrosAuditoria.AnyAsync(x => x.Accion == "Ajustes en Dux" && x.Descripcion.Contains("Activo"))));
    }

    [Fact]
    public async Task Un_503_que_igual_se_registro_no_se_manda_dos_veces()
    {
        if (!datos.Disponible) return;
        await Modo("Activo");
        var pal = await Id("PAL");
        await Guardar(0, pal, 9);
        var id = IdAjuste(await ContarBien(pal, [(0, 9)]));
        dux.RegistrarYResponder503 = 1;
        var r = await Aprobar(id);
        Assert.Equal("Verificado", r.GetProperty("estado").GetString());
        Assert.Single(dux.Posts);
        Assert.Single(dux.MovimientosStock);
        Assert.Equal(9m, dux.StockDe("PAL", null));

        // Un 503 que no se registró: queda sin confirmar; reintentar busca primero y, como no está, lo manda una vez.
        await Guardar(0, pal, 1);
        id = IdAjuste(await ContarBien(pal, [(0, 10)]));
        dux.Fallar(p => p.Metodo == "POST", _ => ServidorDuxFalso.Error(HttpStatusCode.ServiceUnavailable, "SERVICIO_NO_DISPONIBLE", "No disponible", 5), veces: 1);
        r = await Aprobar(id);
        Assert.Equal("SinConfirmar", r.GetProperty("estado").GetString());
        // Aprobar de nuevo no lo toma: hay que reintentar, que busca antes.
        Assert.NotEqual("Verificado", (await Aprobar(id)).GetProperty("estado").GetString());
        var codigo = (await Ajuste(id)).CodExterno;
        var re = (await (await admin.PostAsJsonAsync("/api/dux/ajustes/reintentar", new { ids = new[] { id } })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("resultados")[0];
        Assert.Equal("Verificado", re.GetProperty("estado").GetString());
        Assert.Single(dux.MovimientosStock, m => m.CodExterno == codigo);
        Assert.Contains(dux.PedidosA("v2/ingresos-egresos-stock"), p => p.Metodo == "GET" && p.Parametro("cod_externo") == codigo);
    }

    [Fact]
    public async Task Doble_clic_y_dos_administradores_a_la_vez_mandan_uno_solo()
    {
        if (!datos.Disponible) return;
        await Modo("Activo");
        var otro = await Persona("admin2", "administrador");
        var pal = await Id("PAL");
        await Guardar(0, pal, 12);
        var id = IdAjuste(await ContarBien(pal, [(0, 12)]));
        dux.Demora = TimeSpan.FromMilliseconds(80);
        var resultados = await Task.WhenAll(Aprobar(id), Aprobar(id), Aprobar(id, otro));
        Assert.Single(resultados, x => x.GetProperty("estado").GetString() == "Verificado");
        Assert.Single(dux.Posts);
        Assert.Equal(12m, dux.StockDe("PAL", null));
    }

    [Fact]
    public async Task Un_403_o_un_409_de_Dux_se_explican_y_no_registran_nada()
    {
        if (!datos.Disponible) return;
        await Modo("Activo");
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        dux.SinPermisoDeEscritura = true;
        var r = await Aprobar(id);
        Assert.Equal("Rechazado", r.GetProperty("estado").GetString());
        Assert.Contains("«Ingresos/egresos de stock»", r.GetProperty("mensaje").GetString());

        dux.SinPermisoDeEscritura = false;
        dux.Fallar(p => p.Metodo == "POST", _ => ServidorDuxFalso.Error(HttpStatusCode.Conflict, "STOCK_INSUFICIENTE", "Stock insuficiente para el egreso."), veces: 1);
        r = await Aprobar(id);
        Assert.Equal("Rechazado", r.GetProperty("estado").GetString());
        Assert.Contains("stock insuficiente", r.GetProperty("mensaje").GetString());
        Assert.Empty(dux.MovimientosStock);
        Assert.Equal(10m, dux.StockDe("PAL", null));
    }

    [Fact]
    public async Task En_Prueba_sale_uno_solo_de_una_unidad()
    {
        if (!datos.Disponible) return;
        await Modo("Prueba");
        var pal = await Id("PAL");
        await Guardar(0, pal, 12);
        var dos = IdAjuste(await ContarBien(pal, [(0, 12)]));
        Assert.Equal("Pendiente", (await Aprobar(dos)).GetProperty("estado").GetString());
        var uno = IdAjuste(await ContarBien(pal, [(0, 11)]));
        Assert.Equal("Verificado", (await Aprobar(uno)).GetProperty("estado").GetString());
        var m = await Id("REM", "M");
        await Guardar(0, m, 5);
        var otro = IdAjuste(await ContarBien(m, [(0, 5)]));
        Assert.Contains("ya se mandó", (await Aprobar(otro)).GetProperty("mensaje").GetString());
        Assert.Single(dux.Posts);
    }

    [Fact]
    public async Task El_modo_lo_cambia_solo_un_Administrador_con_confirmacion()
    {
        if (!datos.Disponible) return;
        var encargado = await Persona("encargado1", "encargado");
        Assert.Equal(HttpStatusCode.Forbidden, (await encargado.PutAsJsonAsync("/api/dux/ajustes/configuracion", new { modo = "Activo", confirmar = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await encargado.PostAsJsonAsync("/api/dux/ajustes/aprobar", new { ids = new[] { Guid.NewGuid() } })).StatusCode);
        var r = await admin.PutAsJsonAsync("/api/dux/ajustes/configuracion", new { modo = "Activo", idSucursal = 1, idPersonal = 7 });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("Simulacion", (await admin.GetFromJsonAsync<JsonElement>("/api/dux/ajustes/configuracion")).GetProperty("modo").GetString());
        var opciones = await admin.GetFromJsonAsync<JsonElement>("/api/dux/ajustes/opciones");
        Assert.Equal(2, opciones.GetProperty("personales").GetArrayLength());
        Assert.Empty(dux.Posts);
    }

    [Fact]
    public async Task Descartar_pide_motivo_y_un_conteo_nuevo_reemplaza_al_pendiente()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        var primero = IdAjuste(await ContarBien(pal, [(0, 11)]));
        var segundo = IdAjuste(await ContarBien(pal, [(0, 11)]));
        Assert.Equal(EstadoAjusteDux.Descartado, (await Ajuste(primero)).Estado);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/dux/ajustes/descartar", new { ids = new[] { segundo }, motivo = "" })).StatusCode);
        (await admin.PostAsJsonAsync("/api/dux/ajustes/descartar", new { ids = new[] { segundo }, motivo = "Se contó mal" })).EnsureSuccessStatusCode();
        var a = await Ajuste(segundo);
        Assert.Equal(EstadoAjusteDux.Descartado, a.Estado);
        Assert.Contains("Se contó mal", a.Motivo);
    }

    // ——— Revisión del 29/12: una prueba por punto ———

    [Fact]
    public async Task Punto1_las_vendidas_sin_salir_se_restan_no_superan_lo_contado_y_se_avisa_si_da_mas_que_Dux()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 10);
        var r = await Contar(pal, [(0, 12)], vendidas: 13);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        // 12 contadas − 1 vendida sin salir − Dux 10 = +1.
        var conteo = await ContarBien(pal, [(0, 12)], vendidas: 1);
        Assert.Equal(1m, conteo.GetProperty("diferencia").GetDecimal());
        Assert.Equal(1m, conteo.GetProperty("vendidasSinSalir").GetDecimal());
        var fila = await FilaDeLista(IdAjuste(conteo));
        Assert.Equal(1m, fila.GetProperty("vendidasSinSalir").GetDecimal());
        Assert.Contains("Puede haber ventas sin despachar", fila.GetProperty("aviso").GetString());
    }

    [Fact]
    public async Task Punto2_solo_vale_el_ultimo_conteo_y_no_se_manda_otro_mientras_uno_no_esta_confirmado()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        // Un simulado lo reemplaza un conteo nuevo.
        var simulado = IdAjuste(await ContarBien(pal, [(0, 11)]));
        Assert.Equal("Simulado", (await Aprobar(simulado)).GetProperty("estado").GetString());
        await Modo("Activo");
        var rechazado = IdAjuste(await ContarBien(pal, [(0, 11)]));
        Assert.Equal(EstadoAjusteDux.Descartado, (await Ajuste(simulado)).Estado);
        dux.SinPermisoDeEscritura = true;
        Assert.Equal("Rechazado", (await Aprobar(rechazado)).GetProperty("estado").GetString());
        dux.SinPermisoDeEscritura = false;
        // Se cuenta de nuevo y da cero: el rechazado ya no vale y no se manda.
        Assert.Equal(0m, (await ContarBien(pal, [(0, 10)])).GetProperty("diferencia").GetDecimal());
        Assert.Equal(EstadoAjusteDux.Descartado, (await Ajuste(rechazado)).Estado);
        Assert.NotEqual("Verificado", (await Aprobar(rechazado)).GetProperty("estado").GetString());
        Assert.Single(dux.Posts);

        // Uno sin confirmar (503 que no se registró): no se manda otro del mismo producto hasta resolverlo.
        var m = await Id("REM", "M");
        await Guardar(0, m, 5);
        var dudoso = IdAjuste(await ContarBien(m, [(0, 5)]));
        dux.Fallar(p => p.Metodo == "POST", _ => ServidorDuxFalso.Error(HttpStatusCode.ServiceUnavailable, "SERVICIO_NO_DISPONIBLE", "No disponible", 5), veces: 1);
        Assert.Equal("SinConfirmar", (await Aprobar(dudoso)).GetProperty("estado").GetString());
        var otro = IdAjuste(await ContarBien(m, [(0, 6)]));
        var r = await Aprobar(otro);
        Assert.NotEqual("Verificado", r.GetProperty("estado").GetString());
        Assert.Contains("sin confirmar", r.GetProperty("mensaje").GetString());
        Assert.Equal(2, dux.Posts.Count());
    }

    [Fact]
    public async Task Punto3_un_ajuste_manual_de_Dux_del_mismo_dia_posterior_al_conteo_pide_contar_de_nuevo()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        // Lo de ese día anterior al conteo no cuenta.
        dux.CargarAjusteManual("PAL", null, 1);
        dux.CargarMovimiento("PAL", null, "EGRESO", 1);
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        Assert.Equal("Simulado", (await Aprobar(id)).GetProperty("estado").GetString());
        // Dos ajustes manuales que se compensan, después del conteo: el stock no cambia, pero hay que contar de nuevo.
        id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        dux.CargarAjusteManual("PAL", null, -1);
        dux.CargarAjusteManual("PAL", null, 1);
        var r = await Aprobar(id);
        Assert.Equal("ContarDeNuevo", r.GetProperty("estado").GetString());
        Assert.Contains("ajuste", r.GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task Punto3_si_no_se_pudieron_leer_los_movimientos_de_Dux_al_contar_no_se_aprueba()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        var fallar = true;
        dux.Fallar(p => fallar && p.Ruta == "v2/ajustes-stock", _ => ServidorDuxFalso.Error(HttpStatusCode.InternalServerError, "ERROR_INTERNO", "Falló"));
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        fallar = false;
        var r = await Aprobar(id);
        Assert.Equal("ContarDeNuevo", r.GetProperty("estado").GetString());
        Assert.Contains("movimientos", r.GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task Punto4_un_ajuste_trabado_al_tomarlo_se_retoma_se_reemplaza_o_se_descarta()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        await Trabar(id);
        await TiendaNubeRevisada();
        Assert.Equal("Simulado", (await Reintentar(id)).GetProperty("estado").GetString());

        var reemplazado = IdAjuste(await ContarBien(pal, [(0, 12)]));
        await Trabar(reemplazado);
        var descartado = IdAjuste(await ContarBien(pal, [(0, 13)]));
        Assert.Equal(EstadoAjusteDux.Descartado, (await Ajuste(reemplazado)).Estado);
        await Trabar(descartado);
        var r = await admin.PostAsJsonAsync("/api/dux/ajustes/descartar", new { ids = new[] { descartado }, motivo = "Se trabó" });
        Assert.Equal(1, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("descartados").GetInt32());
    }

    [Fact]
    public async Task Punto4_se_retoma_solo_si_paso_el_plazo_desde_que_se_tomo()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        await TiendaNubeRevisada();
        await EnBase(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AjustesDux\" SET \"Estado\" = 'Enviando', \"TomadoEn\" = now(), \"EnviadoEn\" = NULL WHERE \"Id\" = {id}"));
        Assert.Equal("Enviando", (await Reintentar(id)).GetProperty("estado").GetString());
        await EnBase(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AjustesDux\" SET \"TomadoEn\" = now() - interval '11 minutes' WHERE \"Id\" = {id}"));
        Assert.Equal("Simulado", (await Reintentar(id)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Punto4_cerrar_el_navegador_despues_de_tomarlo_no_corta_el_proceso()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        await TiendaNubeRevisada();
        dux.Demora = TimeSpan.FromMilliseconds(300);
        using var corte = new CancellationTokenSource();
        var aprobando = admin.PostAsJsonAsync("/api/dux/ajustes/aprobar", new { ids = new[] { id } }, corte.Token);
        await Esperar(id, a => a.Estado == EstadoAjusteDux.Enviando);
        corte.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => aprobando);
        var a = await Esperar(id, a => a.Estado != EstadoAjusteDux.Enviando);
        Assert.Equal(EstadoAjusteDux.Simulado, a.Estado);
    }

    [Fact]
    public async Task Punto5_ante_un_429_el_POST_no_se_reintenta_y_queda_para_aprobar_de_nuevo()
    {
        if (!datos.Disponible) return;
        await Modo("Activo");
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        dux.Fallar(p => p.Metodo == "POST", _ => ServidorDuxFalso.Limite(0), veces: 1);
        var r = await Aprobar(id);
        Assert.Equal("Pendiente", r.GetProperty("estado").GetString());
        Assert.Contains("429", r.GetProperty("mensaje").GetString());
        Assert.Single(dux.Posts);
        Assert.Empty(dux.MovimientosStock);
        Assert.Equal("Verificado", (await Aprobar(id)).GetProperty("estado").GetString());
        Assert.Equal(2, dux.Posts.Count());
    }

    [Fact]
    public async Task Punto5_si_justo_antes_de_mandar_la_toma_ya_no_es_suya_no_manda()
    {
        if (!datos.Disponible) return;
        await Modo("Activo");
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        dux.Demora = TimeSpan.FromMilliseconds(250);
        await TiendaNubeRevisada();
        var aprobando = admin.PostAsJsonAsync("/api/dux/ajustes/aprobar", new { ids = new[] { id } });
        await Esperar(id, a => a.Estado == EstadoAjusteDux.Enviando);
        // Otro proceso lo retomó mientras éste releía Dux.
        await EnBase(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AjustesDux\" SET \"Estado\" = 'SinConfirmar' WHERE \"Id\" = {id}"));
        await aprobando;
        Assert.Empty(dux.Posts);
        Assert.Equal(EstadoAjusteDux.SinConfirmar, (await Ajuste(id)).Estado);
    }

    [Fact]
    public async Task Punto6_sin_una_revision_de_Tienda_Nube_posterior_al_conteo_no_se_aprueba_y_se_ven_los_pedidos_sin_emparejar()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 11);
        await TiendaNubeRevisada();
        await PedidoSinEmparejar(9101);
        var id = IdAjuste(await ContarBien(pal, [(0, 11)]));
        var r = await AprobarSinRevisar(id);
        Assert.Equal("Pendiente", r.GetProperty("estado").GetString());
        Assert.Contains("Tienda Nube", r.GetProperty("mensaje").GetString());
        var lista = await admin.GetFromJsonAsync<JsonElement>("/api/dux/ajustes");
        Assert.Equal(1, lista.GetProperty("pedidosSinEmparejar").GetInt32());
        Assert.Equal("Simulado", (await Aprobar(id)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Punto7_al_abrir_se_lee_Dux_en_vivo_y_si_cambia_antes_de_confirmar_se_avisa()
    {
        if (!datos.Disponible) return;
        var pal = await Id("PAL");
        await Guardar(0, pal, 10);
        dux.CambiarStock("PAL", null, -1);
        var ver = await admin.GetFromJsonAsync<JsonElement>($"/api/stock/contar-todo/{pal}");
        Assert.Equal(9m, ver.GetProperty("stockDux").GetDecimal());
        dux.CambiarStock("PAL", null, -1);
        var r = await Contar(pal, [(0, 10)], duxVisto: 9);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var problema = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("duxCambio", problema.GetProperty("motivo").GetString());
        Assert.Contains("venta", problema.GetProperty("title").GetString());
        Assert.Equal(0, await EnBase(db => db.ConteosTotales.CountAsync()));
        Assert.Equal(2m, (await ContarBien(pal, [(0, 10)], duxVisto: 8)).GetProperty("diferencia").GetDecimal());
    }

    [Fact]
    public async Task Punto8_no_hay_exportacion_ni_cargado_a_mano()
    {
        if (!datos.Disponible) return;
        var r = await admin.PostAsJsonAsync("/api/dux/ajustes/cargados-a-mano", new { ids = Array.Empty<Guid>() });
        Assert.Contains(r.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        Assert.False(Enum.IsDefined(typeof(EstadoAjusteDux), "CargadoAMano"));
    }
}
