using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Api.Tests;

/// <summary>
/// Stock por ubicación contra una base propia por prueba: el plano es uno solo y el stock que deja una prueba
/// bloquearía los cambios de plano de la siguiente.
/// </summary>
public sealed class StockTests : IAsyncLifetime
{
    private const string Provisoria = "Provisoria-123";
    private static readonly Guid SectorTenis = Guid.Parse("00000000-0000-0000-0000-00000000a001");
    private static readonly Guid Rack = Guid.NewGuid(), Modular = Guid.NewGuid(), Cajones = Guid.NewGuid(), Mesa = Guid.NewGuid(), Zona = Guid.NewGuid(), Pallet = Guid.NewGuid();

    private readonly BasePrueba datos = new();
    private ApiPrueba api = null!;
    private HttpClient admin = null!;
    private int version;
    private Dictionary<string, Guid> lugares = [];
    private readonly Dictionary<string, Guid> articulos = [];

    public async Task InitializeAsync()
    {
        await datos.InitializeAsync();
        if (!datos.Disponible) return;
        api = new ApiPrueba(datos.Conexion);
        admin = await api.Sesion("admin");
        version = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("version").GetInt32();
        version = await GuardarBien(Plano(), confirmar: true);
        lugares = await Activas();

        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (clave, codigo, talle, color, barras, detalle) in new (string, string, string?, string?, string, long?)[]
                 {
                     ("JO002-41.5", "JO002", "41.5", "Blanco", "779000000415", 1), ("JO002-42", "JO002", "42", "Blanco", "779000000420", 2),
                     ("ULTRA102", "ULTRA102", null, "Chocolate", "779000001021", null), ("PELOTAS", "PEL-3", null, null, "779000000003", null),
                 })
        {
            var a = new Articulo { Codigo = codigo, IdDetalle = detalle, Nombre = $"Artículo {codigo}", Talle = talle, Color = color, CodigosBarra = [barras], Stock = 10, Busqueda = codigo.ToLowerInvariant() };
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

    // ——— El plano de prueba: un rack, un modular, un mueble de cajones, una mesa y una zona ———

    [Fact]
    public async Task PlantasAisladasConTraslado()
    {
        if (!datos.Disponible) return;
        var alta = await admin.PostAsJsonAsync("/api/deposito/plantas", new { nombre = "Alta", establecimiento = "Principal", orden = 1, elevacion = 4 });
        alta.EnsureSuccessStatusCode();
        var id = (await alta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var url = $"/api/deposito?plantaId={id}";
        var editar = await admin.PutAsJsonAsync($"/api/deposito/plantas/{id}", new { nombre = "Entrepiso", establecimiento = "Principal", orden = 2, elevacion = 4.5, conexionX = 2, conexionY = 3 });
        editar.EnsureSuccessStatusCode();
        Assert.Equal(4.5, (await editar.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("elevacion").GetDouble());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/deposito/plantas/{Api.Shared.Database.Plano.IdUnico}")).StatusCode);
        var pedido = new {
            version = 0, plano = Plano(), sectores = Array.Empty<object>(), zonas = Array.Empty<object>(),
            estanterias = new[] { Pieza(Guid.NewGuid(), 1, 1, 1, null, 6, false) }
        };
        var respuesta = await admin.PutAsJsonAsync(url, pedido);
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        const string a = "P01-E01-N01", b = "P06-E01-N01";
        var anterior = lugares[a];
        lugares = await Activas();
        Assert.Equal(anterior, lugares[a]);
        var piso = await admin.GetFromJsonAsync<JsonElement>(url);
        Assert.Single(piso.GetProperty("estanterias").EnumerateArray());
        await MoverBien(admin, "PELOTAS", 3, null, a);
        await MoverBien(admin, "PELOTAS", 2, a, b);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/deposito/plantas/{id}")).StatusCode);
        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Single(await db.RegistrosAuditoria.Where(x => x.Accion == "Traslado").ToListAsync());
        Assert.Equal(id, (await db.Ubicaciones.SingleAsync(x => x.Id == lugares[b])).PlantaId);
        var stock = await admin.GetFromJsonAsync<JsonElement>($"/api/stock/plano?plantaId={id}");
        Assert.Equal(lugares[b], Assert.Single(stock.GetProperty("ubicaciones").EnumerateArray()).GetProperty("id").GetGuid());
        var pb = await admin.GetFromJsonAsync<JsonElement>("/api/deposito");
        Assert.Equal(version, pb.GetProperty("version").GetInt32());
        Assert.Equal(1m, await Api.Features.Stock.Saldos.De(db, anterior, articulos["PELOTAS"], default));
        Assert.Equal(2m, await Api.Features.Stock.Saldos.De(db, lugares[b], articulos["PELOTAS"], default));
    }

    /// <summary>
    /// Las zonas son de su planta, como los sectores y las estanterías: otra planta no muestra las de planta baja, y guardar
    /// lo que se leyó (como hace el editor) no choca con «El elemento ya pertenece a otra planta».
    /// </summary>
    [Fact]
    public async Task Las_zonas_de_planta_baja_no_aparecen_en_otra_planta_y_se_guarda_sin_error()
    {
        if (!datos.Disponible) return;
        var baja = await admin.GetFromJsonAsync<JsonElement>("/api/deposito");
        var zonasBaja = baja.GetProperty("zonas").EnumerateArray().Select(z => z.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(Zona, zonasBaja);

        var alta = await admin.PostAsJsonAsync("/api/deposito/plantas", new { nombre = "Entrepiso", establecimiento = "Principal", orden = 1, elevacion = 4 });
        alta.EnsureSuccessStatusCode();
        var url = $"/api/deposito?plantaId={(await alta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid()}";
        var piso = await admin.GetFromJsonAsync<JsonElement>(url);
        Assert.Empty(piso.GetProperty("zonas").EnumerateArray());

        // Lo que se leyó vuelve tal cual, dos veces: sin plano todavía y con el plano ya guardado.
        for (var vuelta = 0; vuelta < 2; vuelta++)
        {
            var plano = piso.GetProperty("plano");
            var respuesta = await admin.PutAsJsonAsync(url, new
            {
                version = piso.GetProperty("version").GetInt32(),
                plano = plano.ValueKind == JsonValueKind.Null ? Plano() : (object)plano,
                sectores = piso.GetProperty("sectores"),
                estanterias = piso.GetProperty("estanterias"),
                zonas = piso.GetProperty("zonas"),
            });
            Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
            piso = await admin.GetFromJsonAsync<JsonElement>(url);
            Assert.Empty(piso.GetProperty("zonas").EnumerateArray());
        }

        // Planta baja no cambió: las mismas zonas, la misma versión.
        var despues = await admin.GetFromJsonAsync<JsonElement>("/api/deposito");
        Assert.Equal(zonasBaja, despues.GetProperty("zonas").EnumerateArray().Select(z => z.GetProperty("id").GetGuid()).ToList());
        Assert.Equal(version, despues.GetProperty("version").GetInt32());
    }

    private static object Pieza(Guid id, int numero, int niveles, int posiciones, object? mueble, int pasillo = 1, bool conSector = true) => new
    {
        id,
        pasillo,
        numero,
        x = 1 + 2.5 * numero,
        y = 2,
        rotacion = 0,
        ancho = 1.7,
        alto = 1.2,
        profundidad = 0.6,
        niveles,
        posicionesPorNivel = posiciones,
        sectorId = conSector ? SectorTenis : (Guid?)null,
        mueble,
    };

    private static object Plano(int nivelesRack = 3, int pasilloRack = 1, int nivelesCajones = 2, string codigoZona = "CUARENTENA", object? rack = null,
        bool conSector = true, bool conPallet = true, string nombreSector = "Tenis", double xSector = 5, string? codigoSector = null) => new
    {
        nombre = "Depósito",
        ancho = 20,
        largo = 12,
        alto = 4,
        croquisEscala = 0.02,
        croquisX = 0,
        croquisY = 0,
        croquisOpacidad = 0.5,
        sectores = conSector ? new object[] { new { id = SectorTenis, nombre = nombreSector, color = "#2e7d32", x = xSector, y = 5, ancho = 6, largo = 4, rotacion = 0, codigo = codigoSector } } : [],
        estanterias = new[]
        {
            Pieza(Rack, 1, nivelesRack, 1, rack, pasilloRack, conSector),
            Pieza(Modular, 2, 2, 3, new { tipo = "Modular" }, conSector: conSector),
            Pieza(Cajones, 3, nivelesCajones, 2, new { tipo = "Cajones", mostrarCajones = true }, conSector: conSector),
            Pieza(Mesa, 4, 0, 0, new { tipo = "Mesa", colorSuperficie = "#1745ac", estanteInferior = false }, conSector: conSector),
        },
        zonas = new object[] { new { id = Zona, tipo = "Cuarentena", nombre = "Cuarentena", codigo = codigoZona, x = 17, y = 9, ancho = 2, largo = 2, rotacion = 0 } }
            .Concat(conPallet ? [(object)new { id = Pallet, tipo = "Piso", nombre = "Pallet 1", codigo = "PALLET-1", x = 17, y = 5, ancho = 1.2, largo = 1, rotacion = 0 }] : []).ToArray(),
    };

    [Fact]
    public async Task Doble_acceso_conserva_claves_saldos_y_etiquetas_y_protege_la_cara_B()
    {
        if (!datos.Disponible) return;
        const string a = "P01-E01-N01", b = "P01-E01-B01";
        var inicial = lugares[a];
        var cantidad = lugares.Count;
        await MoverBien(admin, "PELOTAS", 5, null, a);
        object Doble(double frente = 0, double reverso = 0)
        {
            var fondos = new List<object>();
            if (frente != 0 || reverso != 0)
                fondos.Add(new { nivel = 1, posicion = 1, frenteCm = frente, reversoCm = reverso });
            return Plano(rack: new { tipo = "Rack", acceso = new { pasilloB = 2, fondos } });
        }
        version = await GuardarBien(Doble(), false);
        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        var registros = await db.RegistrosAuditoria.Where(r => r.EntidadId == Rack.ToString() && r.Accion == "Cambio")
            .Select(r => r.DetalleJson).ToListAsync();
        Assert.Contains(registros, texto => texto.Contains("ConfiguracionMueble", StringComparison.OrdinalIgnoreCase));
        var leido = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("estanterias")
            .EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == Rack);
        Assert.Equal(2, leido.GetProperty("mueble").GetProperty("acceso").GetProperty("pasilloB").GetInt32());
        lugares = await Activas();
        Assert.Equal(cantidad, lugares.Count);
        Assert.Equal(inicial, lugares[a]);
        Assert.Equal(5m, (await Contenido(a))[articulos["PELOTAS"]]);
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarPlano(Doble(45, 16), true)).StatusCode);
        version = await GuardarBien(Doble(60, 0), false);
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarPlano(Doble(0, 60), true)).StatusCode);
        Assert.Equal(cantidad, (await Activas()).Count);
        version = await GuardarBien(Doble(35, 20), false);
        lugares = await Activas();
        Assert.Equal(cantidad + 1, lugares.Count);
        var segunda = lugares[b];
        Assert.NotEqual(inicial, segunda);
        Assert.Empty(await Contenido(b));
        var etiquetas = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito/etiquetas")).GetProperty("etiquetas");
        var etiqueta = etiquetas.EnumerateArray().Single(x => x.GetProperty("codigo").GetString() == b);
        Assert.Equal("B", etiqueta.GetProperty("cara").GetString());
        Assert.Equal(2, etiqueta.GetProperty("pasilloB").GetInt32());
        await MoverBien(admin, "PELOTAS", 2, a, b);
        Assert.Equal(3m, (await Contenido(a))[articulos["PELOTAS"]]);
        Assert.Equal(2m, (await Contenido(b))[articulos["PELOTAS"]]);
        Assert.Equal("stock", await Motivo(await GuardarPlano(Plano(), true)));
        await MoverBien(admin, "PELOTAS", 2, b, null);
        version = await GuardarBien(Plano(), true);
        Assert.False((await Activas()).ContainsKey(b));
        version = await GuardarBien(Doble(35, 20), true);
        Assert.Equal(segunda, (await Activas())[b]);
        Assert.Equal(inicial, (await Activas())[a]);
    }

    [Fact]
    public async Task Tramos_conservan_claves_y_protegen_stock()
    {
        if (!datos.Disponible) return;
        const string a = "P01-E01-N01", b = "P01-E01-T02-N01-C02";
        var inicial = lugares[a];
        await MoverBien(admin, "PELOTAS", 5, null, a);
        var p = JsonSerializer.SerializeToNode(Plano())!;
        var rack = p["estanterias"]![0]!;
        rack["distribucion"] = JsonSerializer.SerializeToNode(new
        {
            ajustes = Array.Empty<object>(),
            tramos = new object[] { new { largoM = 0.7 }, new { niveles = 4, divisiones = new Dictionary<int, int> { [1] = 2 } } }
        });
        version = await GuardarBien(p, false);
        lugares = await Activas();
        Assert.Equal(inicial, lugares[a]);
        Assert.Contains(b, lugares.Keys);
        await MoverBien(admin, "PELOTAS", 2, a, b);
        var uniforme = p.DeepClone();
        uniforme["estanterias"]![0]!["distribucion"] = JsonSerializer.SerializeToNode(new { ajustes = Array.Empty<object>() });
        Assert.Equal("stock", await Motivo(await GuardarPlano(uniforme, true)));
        Assert.Equal(2m, (await Contenido(b))[articulos["PELOTAS"]]);
        rack["distribucion"]!["tramos"]![0]!["largoM"] = 2;
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarPlano(p, true)).StatusCode);
    }

    [Fact]
    public async Task Nichos_preservan_saldos_y_rechazan_dividir_o_unir_ocupados()
    {
        if (!datos.Disponible) return;
        const string codigo = "P01-E02-N01-C01";
        var id = lugares[codigo];
        await MoverBien(admin, "PELOTAS", 3, null, codigo);
        var plano = JsonSerializer.SerializeToNode(Plano())!;
        var m = plano["estanterias"]![1]!;
        var lista = new List<object>();
        for (int n = 1; n <= 2; n++)
            for (int p = 1; p <= 3; p++)
                lista.Add(new { nivel = n, posicion = p, x = (p - 1) * 55, z = (n - 1) * 60, ancho = 55, alto = 60 });
        void Configurar(int ultimo = 0) => m["distribucion"] = JsonSerializer.SerializeToNode(new { ajustes = Array.Empty<object>(), nichos = lista, ultimoNicho = ultimo });
        Configurar();
        version = await GuardarBien(plano, true);
        Assert.Equal(id, (await Activas())[codigo]);
        lista[0] = new { nivel = 1, posicion = 1, x = 0, z = 0, ancho = 53, alto = 60 };
        Configurar();
        version = await GuardarBien(plano, true);
        Assert.Equal(id, (await Activas())[codigo]);
        lista.Add(new { nivel = 21, posicion = 1, x = 0, z = 0, ancho = 25, alto = 60 });
        Configurar(2);
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarPlano(plano, true)).StatusCode);
        lista.RemoveAt(0);
        lista.Add(new { nivel = 21, posicion = 2, x = 25, z = 0, ancho = 30, alto = 60 });
        Configurar(2);
        Assert.Equal("stock", await Motivo(await GuardarPlano(plano, true)));
        lista.RemoveAt(0);
        lista.RemoveAt(lista.Count - 1);
        lista[^1] = new { nivel = 21, posicion = 1, x = 0, z = 0, ancho = 110, alto = 60 };
        Configurar(2);
        Assert.Equal("stock", await Motivo(await GuardarPlano(plano, true)));
        Assert.Equal(3m, (await Contenido(codigo))[articulos["PELOTAS"]]);
    }

    [Fact]
    public async Task Ocupacion_acepta_medidas_parciales_y_conserva_el_saldo()
    {
        if (!datos.Disponible) return;
        var id = articulos["PELOTAS"];
        var ruta = "/api/deposito/medidas/" + id;
        await MoverBien(admin, "PELOTAS", 2, null, "P01-E02-N01-C01");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(ruta, new { ancho = -1, origen = "Medida" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(ruta, new { ancho = 20, origen = "Estimada", pesoKg = 1 })).StatusCode);
        var datosPlano = await admin.GetFromJsonAsync<JsonElement>("/api/deposito/ocupacion");
        Assert.Equal("Estimada", datosPlano.GetProperty("medidas")[0].GetProperty("origen").GetString());
        Assert.Equal(2, datosPlano.GetProperty("saldos")[0].GetProperty("cantidad").GetDecimal());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(ruta, new { ancho = 20, alto = 5, fondo = 10, origen = "Medida", capas = 2, giro = true })).StatusCode);
        datosPlano = await admin.GetFromJsonAsync<JsonElement>("/api/deposito/ocupacion");
        Assert.Equal(2, datosPlano.GetProperty("medidas")[0].GetProperty("capas").GetInt32());
        Assert.Equal(2, datosPlano.GetProperty("saldos")[0].GetProperty("cantidad").GetDecimal());
    }

    [Fact]
    public async Task Contenedores_conservan_saldo_codigo_y_auditoria_al_mover_y_retirar()
    {
        if (!datos.Disponible) return;
        var id = Guid.NewGuid();
        var arriba = Guid.NewGuid();
        var plano = JsonSerializer.SerializeToNode(Plano())!;
        object Caja(Guid clave, string codigo, int? pos, double x = 0, double z = 0, bool apilable = true) =>
            new { id = clave, codigo, tipo = "Cajon", ancho = 25, alto = 20, fondo = 40, apilable, x, z,
                destino = pos == null ? null : new { estanteriaId = Modular, nivel = 1, posicion = pos, caraB = false } };
        object Con(params object[] piezas)
        {
            plano["contenedores"] = JsonSerializer.SerializeToNode(piezas);
            return plano;
        }
        const string padre = "P01-E02-N01-C01";
        var a = Caja(id, "CT-01", 1);
        var b = Caja(arriba, "CT-02", 1, z: 20);
        await MoverBien(admin, "PELOTAS", 1, null, padre);
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarPlano(Con(a), true)).StatusCode);
        await MoverBien(admin, "PELOTAS", 1, padre, null);
        foreach (var mala in new[] { Caja(arriba, "CT-02", 1, x: 24), Caja(arriba, "CT-02", 1, x: 50),
            Caja(arriba, "CT-02", 1, z: 21), Caja(arriba, "CT-02", 1, z: 20, apilable: false), Caja(arriba, "CT-01", 1, x: 25) })
            Assert.Equal(HttpStatusCode.BadRequest, (await GuardarPlano(Con(a, mala), true)).StatusCode);
        version = await GuardarBien(Con(a, b), true);
        lugares = await Activas();
        Assert.Equal(id, lugares["CT-01"]);
        Assert.Equal("contenedores", await Motivo(await Mover(admin, "PELOTAS", 1, null, padre)));
        await MoverBien(admin, "PELOTAS", 3, null, "CT-01");
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarPlano(Con(Caja(id, "CT-01", 2), b), true)).StatusCode);
        version = await GuardarBien(Con(Caja(id, "CT-01", 2), Caja(arriba, "CT-02", 2, x: 25)), true);
        Assert.Equal(id, (await Activas())["CT-01"]);
        Assert.Equal(3m, (await Contenido("CT-01"))[articulos["PELOTAS"]]);
        var cargado = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("contenedores");
        Assert.True(cargado[0].GetProperty("conStock").GetBoolean());
        Assert.False(cargado[1].GetProperty("conStock").GetBoolean());
        version = await GuardarBien(Con(Caja(id, "CT-01", null), Caja(arriba, "CT-02", 2)), true);
        Assert.Equal(3m, (await Contenido("CT-01"))[articulos["PELOTAS"]]);
        var etiquetas = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito/etiquetas")).GetProperty("etiquetas");
        Assert.Contains(etiquetas.EnumerateArray(), x => x.GetProperty("codigo").GetString() == "CT-01");
        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.RegistrosAuditoria.CountAsync(r => r.EntidadId == id.ToString()) >= 3);
        Assert.Equal(1, await db.Movimientos.CountAsync(m => m.HaciaId == id || m.DesdeId == id));
    }

    [Fact]
    public async Task Recepcion_parcial_reserva_controla_y_traslada_sin_duplicar()
    {
        if (!datos.Disponible) return;
        var plano = JsonSerializer.SerializeToNode(Plano())!;
        plano["zonas"]!.AsArray().Add(JsonSerializer.SerializeToNode(new { id=Guid.NewGuid(),tipo="Recepcion",
            nombre="Ingreso",codigo="ING",x=14,y=9,ancho=1,largo=1,rotacion=0 }));
        version = await GuardarBien(plano,true);
        lugares = await Activas();
        const string url="/api/stock/recepciones";
        var inicio=new { origen="Dux", referencia=" FC-12 ", ubicacionId=lugares["ING"] };
        var creada=await admin.PostAsJsonAsync(url,inicio);
        Assert.True(creada.IsSuccessStatusCode,await creada.Content.ReadAsStringAsync());
        var ruta=url+"/"+(await Cuerpo(creada)).GetProperty("id").GetGuid();
        Assert.Equal("duplicada",await Motivo(await admin.PostAsJsonAsync(url,inicio)));
        var articuloId=articulos["PELOTAS"];
        var revision=1;
        object Paso(string accion, int cantidad=1, string? destino=null, string? nota=null) =>
            new { accion, cantidad, articuloId, version=revision, codigo="779000000003", idLectura=Guid.NewGuid(),
                destinoId=destino==null?(Guid?)null:lugares[destino],nota };
        async Task Enviar(object paso)
        {
            var respuesta=await admin.PostAsJsonAsync(ruta,paso);
            Assert.True(respuesta.IsSuccessStatusCode,await respuesta.Content.ReadAsStringAsync());
            revision++;
        }
        await Enviar(Paso("esperar",5));
        var entrada=Paso("recibir",3);
        await Enviar(entrada);
        Assert.Equal("estado",await Motivo(await admin.PostAsJsonAsync(ruta,entrada)));
        Assert.Equal("exceso",await Motivo(await admin.PostAsJsonAsync(ruta,Paso("recibir",4))));
        Assert.Equal("recepcion",await Motivo(await Mover(admin,"PELOTAS",1,"ING",null)));
        await Enviar(Paso("pausar"));
        Assert.Equal("estado",await Motivo(await admin.PostAsJsonAsync(ruta,Paso("controlar"))));
        await Enviar(Paso("continuar"));
        await Enviar(Paso("controlar",2));
        await Enviar(Paso("daño",1,"CUARENTENA","Rota"));
        Assert.Equal("saldo",await Motivo(await admin.PostAsJsonAsync(ruta,Paso("guardar",3,"P01-E01-N01"))));
        await Enviar(Paso("guardar",2,"P01-E01-N01"));
        await Enviar(Paso("cerrar",nota:"Dos faltantes y una rota"));
        Assert.Empty(await Contenido("ING"));
        Assert.Equal(1,(await Contenido("CUARENTENA"))[articuloId]);
        Assert.Equal(2,(await Contenido("P01-E01-N01"))[articuloId]);
    }

    [Fact]
    public async Task Ciclico_ciego_recuenta_movimientos_y_aprueba_sin_ajuste()
    {
        if(!datos.Disponible) return;
        const string url="/api/stock/ciclicos", lugar="P01-E01-N01";
        await MoverBien(admin,"PELOTAS",3,null,lugar);
        var operador=await Persona("ciclos","armador");
        var lista=await admin.GetFromJsonAsync<JsonElement>(url);
        var usuario=lista.GetProperty("opciones").GetProperty("operarios").EnumerateObject().Single(x=>x.Value.GetString()=="ciclos").Name;
        var plan=new {criterio="Ubicación",valor=lugar,operarioId=usuario,fecha=lista.GetProperty("hoy").GetString(),dias=7};
        Assert.Equal(HttpStatusCode.Forbidden,(await operador.PostAsJsonAsync(url,plan)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsJsonAsync(url,plan with {valor="CUARENTENA"})).StatusCode);
        var creado=await admin.PostAsJsonAsync(url,plan);
        creado.EnsureSuccessStatusCode();
        var ruta=url+"/"+(await Cuerpo(creado)).GetProperty("id").GetGuid();
        async Task<JsonElement> Ver(HttpClient cliente)=>await cliente.GetFromJsonAsync<JsonElement>(ruta);
        async Task Paso(HttpClient cliente,string accion,decimal? cantidad=null,string? nota=null,string? codigo=null,HttpStatusCode estado=HttpStatusCode.OK)
        {
            var j=await Ver(cliente);
            var lineas=j.GetProperty("lineas");
            Guid? lineaId=lineas.GetArrayLength()==0?null:lineas[0].GetProperty("id").GetGuid();
            var respuesta=await cliente.PostAsJsonAsync(ruta,new {accion,lineaId,cantidad,nota,codigo,version=j.GetProperty("version").GetInt32()});
            Assert.True(respuesta.StatusCode==estado,accion+" "+respuesta.StatusCode+" "+await respuesta.Content.ReadAsStringAsync());
        }
        await Paso(operador,"iniciar");
        Assert.Equal(JsonValueKind.Null,(await Ver(operador)).GetProperty("lineas")[0].GetProperty("saldo").ValueKind);
        await Paso(operador,"parcial",1,codigo:"OTRO",estado:HttpStatusCode.Conflict);
        await Paso(operador,"parcial",1,codigo:"779000000003");
        await Paso(operador,"pausar");
        await Paso(operador,"reanudar");
        Assert.Equal(1,(await Ver(operador)).GetProperty("lineas")[0].GetProperty("cantidad").GetDecimal());
        await Paso(operador,"contar",3);
        await Paso(operador,"enviar");
        await MoverBien(admin,"PELOTAS",1,null,lugar);
        await Paso(admin,"aprobar",estado:HttpStatusCode.Conflict);
        Assert.True((await Ver(operador)).GetProperty("lineas")[0].GetProperty("recontar").GetBoolean());
        await Paso(operador,"contar",2);
        await Paso(operador,"enviar");
        await Paso(admin,"recontar");
        await Paso(operador,"contar",2);
        await Paso(operador,"enviar");
        await Paso(operador,"aprobar",estado:HttpStatusCode.Forbidden);
        await Paso(admin,"aprobar",estado:HttpStatusCode.BadRequest);
        await Paso(admin,"aprobar",nota:"Faltan dos");
        var articulo=articulos["PELOTAS"];
        Assert.Equal(4,(await Contenido(lugar))[articulo]);
        Assert.Equal(2,(await admin.GetFromJsonAsync<JsonElement>($"/api/stock/articulos/{articulo}")).GetProperty("verificado").GetDecimal());
        Assert.Equal(2,(await admin.GetFromJsonAsync<JsonElement>(url)).GetProperty("jornadas").GetArrayLength());
    }

    [Fact]
    public async Task Ciclico_filtra_los_seis_alcances_y_excluye_cuarentena()
    {
        if(!datos.Disponible) return;
        const string url="/api/stock/ciclicos", lugar="P01-E01-N01";
        var id=articulos["PELOTAS"];
        await MoverBien(admin,"PELOTAS",2,null,lugar);
        await MoverBien(admin,"PELOTAS",1,null,"CUARENTENA");
        (await admin.PutAsJsonAsync($"/api/stock/articulos/{id}/clasificacion",new {marca="Cancha",categoria="Juego"})).EnsureSuccessStatusCode();
        var lista=await admin.GetFromJsonAsync<JsonElement>(url);
        var operarioId=lista.GetProperty("opciones").GetProperty("operarios").EnumerateObject().Single(x=>x.Value.GetString()=="admin").Name;
        foreach(var (criterio,valor) in new[]{("Sector",SectorTenis.ToString()),("Mobiliario",Rack.ToString()),
            ("Ubicación",lugar),("Marca","Cancha"),("Categoría","Juego"),("SKU","PEL-3")})
        {
            var alta=await admin.PostAsJsonAsync(url,new {criterio,valor,operarioId,fecha=lista.GetProperty("hoy").GetString(),dias=0});
            alta.EnsureSuccessStatusCode();
            var ruta=url+"/"+(await Cuerpo(alta)).GetProperty("id").GetGuid();
            (await admin.PostAsJsonAsync(ruta,new {accion="iniciar",version=1})).EnsureSuccessStatusCode();
            var lineas=(await admin.GetFromJsonAsync<JsonElement>(ruta)).GetProperty("lineas").EnumerateArray().ToArray();
            Assert.Contains(lineas,l=>l.GetProperty("lugar").GetString()==lugar && l.GetProperty("articuloId").GetString()==id.ToString());
            Assert.DoesNotContain(lineas,l=>l.GetProperty("lugar").GetString()=="CUARENTENA");
        }
    }

    [Fact]
    public async Task Abc_excluye_traslados_deshacer_y_fuera_de_periodo_conserva_excepciones()
    {
        if(!datos.Disponible) return;
        const string url="/api/stock/abc", lugar="P01-E01-N01";
        var plan=new {dias=15,metrica="Unidades",minimo=1,hastaA=80,hastaB=95,cadaDias=1,version=0};
        var lector=await Persona("abc-op","armador");
        Assert.Equal(HttpStatusCode.Forbidden,(await lector.PostAsJsonAsync(url+"/calcular",plan)).StatusCode);
        foreach(var clave in new[]{"JO002-41.5","JO002-42"})
            await MoverBien(admin,clave,10,null,lugar);
        await using var alcance=api.Services.CreateAsyncScope();
        var db=alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Movimientos.Add(new Movimiento {FechaHora=DateTimeOffset.UtcNow.AddDays(-30),
            ArticuloId=articulos["JO002-42"],Cantidad=1,DesdeId=lugares[lugar],Usuario="admin",Motivo=MotivoMovimiento.Retirar});
        await db.SaveChangesAsync();
        await MoverBien(admin,"JO002-42",1,lugar,"P01-E01-N02");
        var retiro=await MoverBien(admin,"JO002-42",1,lugar,null);
        (await admin.PostAsync($"/api/stock/movimientos/{retiro}/deshacer",null)).EnsureSuccessStatusCode();
        await MoverBien(admin,"JO002-41.5",5,lugar,null);
        await MoverBien(admin,"JO002-42",1,lugar,null);
        var cantidad=db.Movimientos.Count();
        (await admin.PostAsJsonAsync(url+"/calcular",plan)).EnsureSuccessStatusCode();
        var sku=(await admin.GetFromJsonAsync<JsonElement>(url+"?nivel=SKU&buscar=JO002")).GetProperty("lista")[0];
        Assert.Equal(6,sku.GetProperty("unidades").GetDecimal());
        Assert.Equal(2,sku.GetProperty("salidas").GetInt32());
        var cambio=new {id="S:JO002",clase="B",motivo="Temporal",version=1};
        (await admin.PutAsJsonAsync(url+"/excepcion",cambio)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PutAsJsonAsync(url+"/excepcion",cambio)).StatusCode);
        (await admin.PostAsJsonAsync(url+"/calcular",plan with {version=2})).EnsureSuccessStatusCode();
        var variantes=await admin.GetFromJsonAsync<JsonElement>(url+"?clase=Manual");
        Assert.Equal(2,variantes.GetProperty("total").GetInt32());
        var id=articulos["JO002-42"];
        var plano=await lector.GetFromJsonAsync<JsonElement>($"/api/stock/plano?articuloId={id}");
        Assert.Equal("B",plano.GetProperty("abc").GetProperty(id.ToString()).GetString());
        Assert.Equal(cantidad,db.Movimientos.Count());
        Assert.True(db.RegistrosAuditoria.Any(a=>a.Accion=="Excepción ABC" && a.Usuario=="admin"));
    }

    [Fact]
    public async Task Abc_periodico_recalcula_solo_al_vencer_y_prioriza_conteos_sin_ajustes()
    {
        if (!datos.Disponible) return;
        const string lugar="P01-E01-N01", ciclos="/api/stock/ciclicos";
        await MoverBien(admin,"JO002-42",10,null,lugar);
        await MoverBien(admin,"PELOTAS",10,null,lugar);
        await MoverBien(admin,"JO002-42",1,lugar,null);
        (await admin.PostAsJsonAsync("/api/stock/abc/calcular",new {cadaDias=1,minimo=1})).EnsureSuccessStatusCode();
        await MoverBien(admin,"PELOTAS",9,lugar,null);
        await using var alcance=api.Services.CreateAsyncScope();
        var db=alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        var plan=await db.PlanesAbc.SingleAsync();
        plan.Calculado=DateTimeOffset.UtcNow.AddDays(-2);
        await db.SaveChangesAsync();
        var movimientos=await db.Movimientos.CountAsync();
        for(var i=0;i<2;i++)
            await Api.Features.Stock.AbcEndpoints.Recalcular(db,null,null,CancellationToken.None);
        Assert.Equal(2,plan.Version);
        Assert.Equal(1,await db.RegistrosAuditoria.CountAsync(a=>a.Accion=="Cálculo periódico" && a.Usuario=="Sistema"));
        Assert.Equal(movimientos,await db.Movimientos.CountAsync());
        var lista=await admin.GetFromJsonAsync<JsonElement>(ciclos);
        var operarioId=lista.GetProperty("opciones").GetProperty("operarios").EnumerateObject().Single(x=>x.Value.GetString()=="admin").Name;
        var alta=await admin.PostAsJsonAsync(ciclos,new {criterio="Ubicación",valor=lugar,operarioId,fecha=lista.GetProperty("hoy").GetString(),dias=0});
        alta.EnsureSuccessStatusCode();
        var ruta=ciclos+"/"+(await Cuerpo(alta)).GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync(ruta,new {accion="iniciar",version=1})).EnsureSuccessStatusCode();
        var lineas=(await admin.GetFromJsonAsync<JsonElement>(ruta)).GetProperty("lineas");
        Assert.Equal(articulos["PELOTAS"],lineas[0].GetProperty("articuloId").GetGuid());
        Assert.Equal("A",lineas[0].GetProperty("prioridad").GetString());
        Assert.Equal("B",lineas[1].GetProperty("prioridad").GetString());
        Assert.Equal(JsonValueKind.Null,lineas[0].GetProperty("saldo").ValueKind);
    }

    private Task<HttpResponseMessage> GuardarPlano(object plano, bool confirmar)
    {
        var p = JsonSerializer.SerializeToNode(plano)!.AsObject();
        var pedido = new { version, confirmarReimpresion = confirmar, plano = new { nombre = "Depósito", ancho = 20, largo = 12, alto = 4, croquisEscala = 0.02, croquisX = 0, croquisY = 0, croquisOpacidad = 0.5 }, sectores = p["sectores"], estanterias = p["estanterias"], zonas = p["zonas"], contenedores = p["contenedores"] };
        return admin.PutAsJsonAsync("/api/deposito", pedido);
    }

    private async Task<int> GuardarBien(object plano, bool confirmar)
    {
        var r = await GuardarPlano(plano, confirmar);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Cuerpo(r)).GetProperty("version").GetInt32();
    }

    private async Task<Dictionary<string, Guid>> Activas() =>
        (await admin.GetFromJsonAsync<JsonElement[]>("/api/deposito/ubicaciones"))!.ToDictionary(u => u.GetProperty("codigo").GetString()!, u => u.GetProperty("id").GetGuid());

    private async Task<HttpClient> Persona(string usuario, string perfil)
    {
        var r = await admin.PostAsJsonAsync("/api/usuarios", new { nombre = usuario, nombreUsuario = usuario, password = Provisoria, perfil, activo = true, ajustes = new { } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return await api.Sesion(usuario, Provisoria);
    }

    // ——— Movimientos ———

    private Task<HttpResponseMessage> Mover(HttpClient c, string articulo, decimal cantidad, string? desde, string? hacia, Guid? idLectura = null, decimal? faltaVista = null) =>
        c.PostAsJsonAsync("/api/stock/movimientos", new
        {
            articuloId = articulos[articulo],
            cantidad,
            desdeId = desde is null ? (Guid?)null : lugares[desde],
            haciaId = hacia is null ? (Guid?)null : lugares[hacia],
            idLectura,
            faltaVista,
        });

    private async Task<long> MoverBien(HttpClient c, string articulo, decimal cantidad, string? desde, string? hacia, Guid? idLectura = null)
    {
        var r = await Mover(c, articulo, cantidad, desde, hacia, idLectura);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Cuerpo(r)).GetProperty("id").GetInt64();
    }

    private static async Task<string?> Motivo(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        return (await Cuerpo(r)).GetProperty("motivo").GetString();
    }

    /// <summary>El cuerpo, leído como texto para poder leerlo más de una vez.</summary>
    private static async Task<JsonElement> Cuerpo(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    /// <summary>Lo que hay en una ubicación: artículo → cantidad.</summary>
    private async Task<Dictionary<Guid, decimal>> Contenido(string codigo, Guid? id = null)
    {
        var r = await admin.GetFromJsonAsync<JsonElement>($"/api/stock/ubicaciones/{id ?? lugares[codigo]}");
        return r.GetProperty("contenido").EnumerateArray().ToDictionary(c => c.GetProperty("articulo").GetProperty("id").GetGuid(), c => c.GetProperty("cantidad").GetDecimal());
    }

    private async Task<decimal> Saldo(string codigo, string articulo) => (await Contenido(codigo)).GetValueOrDefault(articulos[articulo]);

    // ——— Pruebas ———

    [Fact]
    public async Task Cada_perfil_ve_o_mueve_segun_sus_permisos()
    {
        if (!datos.Disponible) return;
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/stock/lectura?codigo=P01-E01-N01")).StatusCode);
        var consulta = await Persona("consulta-stk", "consulta");
        var embalador = await Persona("embalador-stk", "embalador");
        var armador = await Persona("armador-stk", "armador");
        var recepcion = await Persona("recepcion-stk", "recepcion");
        var encargado = await Persona("encargado-stk", "encargado");

        foreach (var c in new[] { consulta, embalador, armador, recepcion, encargado })
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/stock/lectura?codigo=P01-E01-N01")).StatusCode);
        foreach (var c in new[] { consulta, embalador })
            Assert.Equal(HttpStatusCode.Forbidden, (await Mover(c, "PELOTAS", 1, null, "P01-E01-N01")).StatusCode);
        await MoverBien(recepcion, "PELOTAS", 1, null, "P01-E01-N01");
        await MoverBien(armador, "PELOTAS", 1, "P01-E01-N01", null);

        var configuracion = new { ubicacionFijaId = lugares["P01-E01-N01"], noSeGuarda = false };
        foreach (var c in new[] { consulta, armador, recepcion })
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync($"/api/stock/articulos/{articulos["PELOTAS"]}/configuracion", configuracion)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await encargado.PutAsJsonAsync($"/api/stock/articulos/{articulos["PELOTAS"]}/configuracion", configuracion)).StatusCode);
    }

    [Theory]
    [InlineData("P01-E01-N01", "rack")]
    [InlineData("P01-E02-N02-C03", "modular")]
    [InlineData("P01-E03-N01-C02", "cajones")]
    [InlineData("CUARENTENA", "zona")]
    public async Task Se_guarda_y_retira_con_decimales_en_cada_mueble_que_almacena_y_en_las_zonas(string codigo, string tipo)
    {
        if (!datos.Disponible) return;
        var lectura = await admin.GetFromJsonAsync<JsonElement>($"/api/stock/lectura?codigo={codigo.ToLowerInvariant()}");
        Assert.Equal("ubicacion", lectura.GetProperty("tipo").GetString());
        Assert.Equal(tipo, lectura.GetProperty("ubicacion").GetProperty("tipo").GetString());

        await MoverBien(admin, "ULTRA102", 2.5m, null, codigo);
        await MoverBien(admin, "ULTRA102", 0.125m, null, codigo);
        await MoverBien(admin, "ULTRA102", 1.375m, codigo, null);
        Assert.Equal(1.25m, await Saldo(codigo, "ULTRA102"));
        // El saldo no alcanza: no se retira, y el saldo sigue igual.
        var r = await Mover(admin, "ULTRA102", 1.26m, codigo, null);
        Assert.Equal("saldo", await Motivo(r));
        Assert.Equal(1.25m, await Saldo(codigo, "ULTRA102"));
        foreach (var mala in new[] { 0m, -1m, 0.0001m, 1_000_001m })
            Assert.Equal(HttpStatusCode.BadRequest, (await Mover(admin, "ULTRA102", mala, null, codigo)).StatusCode);

        var producto = await admin.GetFromJsonAsync<JsonElement>($"/api/stock/articulos/{articulos["ULTRA102"]}");
        Assert.Equal(1.25m, producto.GetProperty("ubicado").GetDecimal());
        Assert.Equal(codigo, producto.GetProperty("ubicaciones")[0].GetProperty("ubicacion").GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task En_una_mesa_no_se_guarda_nada()
    {
        if (!datos.Disponible) return;
        var lectura = await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=P01-E04");
        Assert.Equal("mesa", lectura.GetProperty("tipo").GetString());
        Assert.DoesNotContain(lugares.Keys, k => k.StartsWith("P01-E04"));
        Assert.Equal("mueble", (await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=P01-E02")).GetProperty("tipo").GetString());
        // Ni siquiera con un Id inventado.
        var r = await admin.PostAsJsonAsync("/api/stock/movimientos", new { articuloId = articulos["PELOTAS"], cantidad = 1, haciaId = Mesa });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task La_lectura_reconoce_codigos_de_barra_y_un_codigo_con_varios_talles()
    {
        if (!datos.Disponible) return;
        var barras = await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=779000000415");
        Assert.Equal("articulo", barras.GetProperty("tipo").GetString());
        Assert.Equal("41.5", Assert.Single(barras.GetProperty("articulos").EnumerateArray()).GetProperty("talle").GetString());
        var talles = await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=JO002");
        Assert.Equal(["41.5", "42"], talles.GetProperty("articulos").EnumerateArray().Select(a => a.GetProperty("talle").GetString()));
        Assert.Equal("nada", (await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=NO-EXISTE")).GetProperty("tipo").GetString());
    }

    [Fact]
    public async Task El_saldo_es_la_suma_y_los_movimientos_no_se_cambian_ni_se_borran()
    {
        if (!datos.Disponible) return;
        await MoverBien(admin, "PELOTAS", 5, null, "P01-E01-N01");
        await MoverBien(admin, "PELOTAS", 2, "P01-E01-N01", "P01-E01-N02");
        await MoverBien(admin, "PELOTAS", 1, "P01-E01-N02", null);
        Assert.Equal(3, await Saldo("P01-E01-N01", "PELOTAS"));
        Assert.Equal(1, await Saldo("P01-E01-N02", "PELOTAS"));

        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var sql in new[] { "UPDATE \"Movimientos\" SET \"Cantidad\" = 99", "DELETE FROM \"Movimientos\"", "TRUNCATE \"Movimientos\" CASCADE" })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
            Assert.Contains("no se editan ni se borran", error.MessageText);
        }
        Assert.Equal(3, await db.Movimientos.CountAsync());
        Assert.Equal(3, await Saldo("P01-E01-N01", "PELOTAS"));
        // Tampoco desde la API: no hay ruta para editar ni borrar.
        Assert.False((await admin.DeleteAsync("/api/stock/movimientos/1")).IsSuccessStatusCode);
        Assert.False((await admin.PutAsJsonAsync("/api/stock/movimientos/1", new { cantidad = 99 })).IsSuccessStatusCode);
        Assert.Equal(3, await Saldo("P01-E01-N01", "PELOTAS"));
    }

    [Fact]
    public async Task Se_guardan_productos_distintos_en_el_mismo_lugar_sin_aviso()
    {
        if (!datos.Disponible) return;
        var armador = await Persona("armador-gav", "armador");
        const string gaveta = "P01-E02-N01-C01";
        await MoverBien(armador, "JO002-41.5", 2, null, gaveta);
        await MoverBien(armador, "JO002-42", 1, null, gaveta);
        await MoverBien(armador, "ULTRA102", 1, null, gaveta);
        await MoverBien(armador, "PELOTAS", 3, null, "P01-E01-N01");
        await MoverBien(armador, "PELOTAS", 1, "P01-E01-N01", gaveta);
        Assert.Equal(new Dictionary<Guid, decimal>
        {
            [articulos["JO002-41.5"]] = 2, [articulos["JO002-42"]] = 1, [articulos["ULTRA102"]] = 1, [articulos["PELOTAS"]] = 1,
        }, await Contenido(gaveta));

        // Deshacer devuelve a donde estaba, aunque ahí haya otros productos.
        var retiro = await MoverBien(armador, "JO002-42", 1, gaveta, null);
        Assert.True((await armador.PostAsync($"/api/stock/movimientos/{retiro}/deshacer", null)).IsSuccessStatusCode);
        Assert.Equal(1, await Saldo(gaveta, "JO002-42"));

        var historial = await armador.GetFromJsonAsync<JsonElement[]>($"/api/stock/movimientos?ubicacionId={lugares[gaveta]}");
        Assert.All(historial!, m => Assert.False(m.GetProperty("otroArticuloEnLaGaveta").GetBoolean()));
        await using var alcance = api.Services.CreateAsyncScope();
        Assert.False(await alcance.ServiceProvider.GetRequiredService<AppDbContext>().RegistrosAuditoria.AnyAsync(r => r.Accion == "Otro artículo en la gaveta"));
        // El permiso para mezclar ya no existe.
        var opciones = await admin.GetStringAsync("/api/usuarios/opciones");
        Assert.DoesNotContain("stock.mezclar", opciones);
    }

    [Fact]
    public async Task Se_guarda_en_un_sector_y_en_el_piso_y_mover_o_renombrar_el_sector_no_cambia_el_stock()
    {
        if (!datos.Disponible) return;
        // El sector del plano tiene su ubicación, con código sacado del nombre; el pallet es una zona de tipo piso.
        var sector = await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=sec-tenis");
        Assert.Equal("ubicacion", sector.GetProperty("tipo").GetString());
        Assert.Equal("sector", sector.GetProperty("ubicacion").GetProperty("tipo").GetString());
        Assert.Equal(SectorTenis, sector.GetProperty("ubicacion").GetProperty("sectorId").GetGuid());
        var pallet = await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=PALLET-1");
        Assert.Equal("piso", pallet.GetProperty("ubicacion").GetProperty("tipo").GetString());

        await MoverBien(admin, "PELOTAS", 4, null, "SEC-TENIS");
        await MoverBien(admin, "ULTRA102", 2, null, "SEC-TENIS");
        await MoverBien(admin, "JO002-42", 6, null, "PALLET-1");
        await MoverBien(admin, "PELOTAS", 1, "SEC-TENIS", "PALLET-1");
        Assert.Equal(3, await Saldo("SEC-TENIS", "PELOTAS"));
        Assert.Equal(2, (await Contenido("PALLET-1")).Count);

        // Mover y renombrar el sector: misma ubicación, mismo código, mismo stock. El plano lo devuelve con su código.
        var id = lugares["SEC-TENIS"];
        version = await GuardarBien(Plano(nombreSector: "Calzado", xSector: 6), confirmar: false);
        var ahora = await Activas();
        Assert.Equal(id, ahora["SEC-TENIS"]);
        Assert.Equal(3, await Saldo("SEC-TENIS", "PELOTAS"));
        var plano = await admin.GetFromJsonAsync<JsonElement>("/api/deposito");
        Assert.Equal("SEC-TENIS", plano.GetProperty("sectores")[0].GetProperty("codigo").GetString());
        // La zona del sector no se dibuja como zona.
        Assert.DoesNotContain(plano.GetProperty("zonas").EnumerateArray(), z => z.GetProperty("codigo").GetString() == "SEC-TENIS");
        Assert.Contains("Calzado", (await admin.GetFromJsonAsync<JsonElement>($"/api/stock/ubicaciones/{id}")).GetProperty("ubicacion").GetProperty("descripcion").GetString());

        // El código se puede cambiar, como el de una zona; con stock, pide confirmación y el stock sigue en la misma ubicación.
        Assert.Equal("reimprimir", await Motivo(await GuardarPlano(Plano(nombreSector: "Calzado", xSector: 6, codigoSector: "CALZADO"), false)));
        version = await GuardarBien(Plano(nombreSector: "Calzado", xSector: 6, codigoSector: "CALZADO"), confirmar: true);
        lugares = await Activas();
        Assert.Equal(id, lugares["CALZADO"]);
        // No puede repetir el código de una zona.
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarPlano(Plano(codigoSector: "CUARENTENA"), true)).StatusCode);

        // La ubicación fija puede ser un sector o un piso.
        var fija = await admin.PutAsJsonAsync($"/api/stock/articulos/{articulos["PELOTAS"]}/configuracion", new { ubicacionFijaId = lugares["PALLET-1"], noSeGuarda = false });
        Assert.Equal(HttpStatusCode.OK, fija.StatusCode);
    }

    [Fact]
    public async Task Quitar_un_sector_o_una_zona_con_stock_se_frena_y_vacios_se_quitan()
    {
        if (!datos.Disponible) return;
        await MoverBien(admin, "PELOTAS", 2, null, "SEC-TENIS");
        await MoverBien(admin, "ULTRA102", 1, null, "PALLET-1");
        var sinSector = await GuardarPlano(Plano(conSector: false), confirmar: true);
        Assert.Equal("stock", await Motivo(sinSector));
        Assert.Equal("SEC-TENIS", (await Cuerpo(sinSector)).GetProperty("stock")[0].GetProperty("codigo").GetString());
        Assert.Equal("stock", await Motivo(await GuardarPlano(Plano(conPallet: false), confirmar: true)));
        Assert.Contains("SEC-TENIS", (await Activas()).Keys);

        // Vacíos, se quitan: la ubicación queda inactiva y su historial sigue.
        await MoverBien(admin, "PELOTAS", 2, "SEC-TENIS", null);
        await MoverBien(admin, "ULTRA102", 1, "PALLET-1", null);
        version = await GuardarBien(Plano(conSector: false, conPallet: false), confirmar: true);
        var activas = await Activas();
        Assert.DoesNotContain("SEC-TENIS", activas.Keys);
        Assert.DoesNotContain("PALLET-1", activas.Keys);
        Assert.Equal("inactiva", (await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=SEC-TENIS")).GetProperty("tipo").GetString());
        var historial = await admin.GetFromJsonAsync<JsonElement[]>($"/api/stock/movimientos?ubicacionId={lugares["SEC-TENIS"]}");
        Assert.Equal(2, historial!.Length);
    }

    /// <summary>Pone el stock de Dux de un artículo, como lo dejaría la sincronización.</summary>
    private async Task Dux(string articulo, decimal? stock)
    {
        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Articulos.Where(a => a.Id == articulos[articulo]).ExecuteUpdateAsync(s => s.SetProperty(a => a.Stock, stock));
    }

    private async Task<JsonElement> Producto(string articulo) => await admin.GetFromJsonAsync<JsonElement>($"/api/stock/articulos/{articulos[articulo]}");

    [Fact]
    public async Task Local_se_calcula_con_Dux_lo_pagado_sin_retirar_y_lo_ubicado()
    {
        if (!datos.Disponible) return;
        var armador = await Persona("armador-local", "armador");
        var consulta = await Persona("consulta-local", "consulta");
        var marcar = new { ids = new[] { articulos["PELOTAS"], articulos["ULTRA102"], articulos["JO002-42"] }, enLocal = true };
        Assert.Equal(HttpStatusCode.Forbidden, (await consulta.PutAsJsonAsync("/api/stock/articulos/local", marcar)).StatusCode);
        // Alcanza con poder mover mercadería, y se marcan varios a la vez.
        var r = await armador.PutAsJsonAsync("/api/stock/articulos/local", marcar);
        Assert.Equal(3, (await Cuerpo(r)).GetProperty("cambiados").GetInt32());

        // Dux 10, ubicado 3: en el local hay 7.
        await MoverBien(admin, "PELOTAS", 3, null, "P01-E01-N01");
        var pelotas = await Producto("PELOTAS");
        Assert.True(pelotas.GetProperty("articulo").GetProperty("enLocal").GetBoolean());
        Assert.Equal(7m, pelotas.GetProperty("local").GetProperty("cantidad").GetDecimal());
        Assert.Equal(0m, pelotas.GetProperty("falta").GetDecimal());

        // Un pedido pagado sin retirar: Dux ya lo descontó (8), pero sigue acá. En el local siguen 7.
        await Dux("PELOTAS", 8);
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Pedidos.Add(new Pedido
            {
                IdTiendaNube = 900, Numero = 900, EstadoTienda = "open", PagoTienda = "paid", Estado = EstadoPedido.PorPreparar,
                Lineas = [new LineaPedido { IdTiendaNube = 1, Sku = "PEL-3", Nombre = "Pelotas", Cantidad = 2, Estado = EstadoLinea.Emparejada, ArticuloId = articulos["PELOTAS"] }],
            });
            await db.SaveChangesAsync();
        }
        pelotas = await Producto("PELOTAS");
        Assert.Equal(7m, pelotas.GetProperty("local").GetProperty("cantidad").GetDecimal());
        Assert.Equal(2m, pelotas.GetProperty("pagadoSinRetirar").GetDecimal());

        // Ubicado de más: Local 0 y la diferencia como sobrante.
        await Dux("ULTRA102", 1);
        await MoverBien(admin, "ULTRA102", 3, null, "CUARENTENA");
        var ultra = (await Producto("ULTRA102")).GetProperty("local");
        Assert.Equal((0m, 2m), (ultra.GetProperty("cantidad").GetDecimal(), ultra.GetProperty("sobrante").GetDecimal()));

        // Dux no informa stock: sin dato.
        await Dux("JO002-42", null);
        var jo = (await Producto("JO002-42")).GetProperty("local");
        Assert.Equal(JsonValueKind.Null, jo.GetProperty("cantidad").ValueKind);
        Assert.True(jo.GetProperty("sinDato").GetBoolean());

        // Lo marcado Local no está «sin ubicar»: ni en la lista de la carga ni en la comparación.
        var faltan = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?porPagina=100");
        Assert.DoesNotContain(faltan.GetProperty("articulos").EnumerateArray(), x => x.GetProperty("articulo").GetProperty("enLocal").GetBoolean());
        var comparacion = await admin.GetFromJsonAsync<JsonElement>("/api/pedidos/comparacion");
        Assert.DoesNotContain(comparacion.GetProperty("filas").EnumerateArray(), f => f.GetProperty("id").GetGuid() == articulos["PELOTAS"]);
        var enLocal = await admin.GetFromJsonAsync<JsonElement>("/api/pedidos/comparacion?tipo=local");
        Assert.Equal(7m, enLocal.GetProperty("filas").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == articulos["PELOTAS"]).GetProperty("local").GetDecimal());

        // «No se guarda» y «Local» no van juntos, para ningún lado; y queda en la auditoría.
        var url = $"/api/stock/articulos/{articulos["JO002-42"]}/configuracion";
        Assert.Equal("enLocal", await Motivo(await admin.PutAsJsonAsync(url, new { ubicacionFijaId = (Guid?)null, noSeGuarda = true })));
        await armador.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["JO002-42"] }, enLocal = false });
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(url, new { ubicacionFijaId = (Guid?)null, noSeGuarda = true })).StatusCode);
        var omitidos = await Cuerpo(await armador.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["JO002-42"] }, enLocal = true }));
        Assert.Equal((0, "JO002"), (omitidos.GetProperty("cambiados").GetInt32(), omitidos.GetProperty("omitidos")[0].GetProperty("codigo").GetString()));
        await using var alcance2 = api.Services.CreateAsyncScope();
        var auditoria = await alcance2.ServiceProvider.GetRequiredService<AppDbContext>().RegistrosAuditoria.AsNoTracking()
            .Where(a => a.Entidad == "Articulo" && a.Usuario == "armador-local" && a.DetalleJson.Contains("EnLocal")).CountAsync();
        Assert.Equal(4, auditoria);
    }

    [Fact]
    public async Task La_lista_de_lo_que_falta_ubicar_busca_sin_acentos_ordena_pagina_y_muestra_el_avance()
    {
        if (!datos.Disponible) return;
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Articulos.Where(a => a.Id == articulos["ULTRA102"]).ExecuteUpdateAsync(s => s.SetProperty(a => a.Busqueda, "ultra102 paleta ultra chocolate"));
            db.Articulos.Add(new Articulo { Codigo = "BOLSO", Nombre = "Bolso Pádel", Stock = 30, Busqueda = "bolso bolso padel" });
            db.Articulos.Add(new Articulo { Codigo = "ENVIO", Nombre = "Envío", Stock = 50, NoSeGuarda = true, Busqueda = "envio" });
            await db.SaveChangesAsync();
        }
        await MoverBien(admin, "PELOTAS", 4, null, "P01-E01-N01");
        var lista = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?porPagina=2");
        Assert.Equal(5, lista.GetProperty("total").GetInt32());
        var primera = lista.GetProperty("articulos").EnumerateArray().ToList();
        Assert.Equal(2, primera.Count);
        // De lo que más falta a lo que menos: el bolso (30) primero.
        Assert.Equal(("BOLSO", 30m), (primera[0].GetProperty("articulo").GetProperty("codigo").GetString(), primera[0].GetProperty("falta").GetDecimal()));
        var ultima = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?porPagina=2&pagina=3");
        Assert.Equal(("PEL-3", 6m), (ultima.GetProperty("articulos")[0].GetProperty("articulo").GetProperty("codigo").GetString(), ultima.GetProperty("articulos")[0].GetProperty("falta").GetDecimal()));
        // Sin acentos: «padel» encuentra «Pádel»; lo que no se guarda no aparece.
        var bolso = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?buscar=PADEL");
        Assert.Equal("BOLSO", Assert.Single(bolso.GetProperty("articulos").EnumerateArray()).GetProperty("articulo").GetProperty("codigo").GetString());
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?buscar=envio")).GetProperty("total").GetInt32());
        // La búsqueda muestra cada variante por separado, aunque no le falte nada.
        await MoverBien(admin, "JO002-42", 10, null, "P01-E01-N02");
        var talles = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?buscar=jo002&lista=todos&orden=codigo");
        Assert.Equal([("41.5", 10m), ("42", 0m)], talles.GetProperty("articulos").EnumerateArray()
            .Select(x => (x.GetProperty("articulo").GetProperty("talle").GetString(), x.GetProperty("falta").GetDecimal())));
        var nombres = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?orden=nombre");
        Assert.Equal("Artículo JO002", nombres.GetProperty("articulos")[0].GetProperty("articulo").GetProperty("nombre").GetString());

        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["ULTRA102"] }, enLocal = true });
        var avance = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga/avance");
        Assert.Equal((2, 14m), (avance.GetProperty("ubicados").GetProperty("productos").GetInt32(), avance.GetProperty("ubicados").GetProperty("unidades").GetDecimal()));
        Assert.Equal((1, 10m), (avance.GetProperty("enLocal").GetProperty("productos").GetInt32(), avance.GetProperty("enLocal").GetProperty("unidades").GetDecimal()));
        Assert.Equal((3, 46m), (avance.GetProperty("porUbicar").GetProperty("productos").GetInt32(), avance.GetProperty("porUbicar").GetProperty("unidades").GetDecimal()));
    }

    [Fact]
    public async Task Dos_personas_guardando_lo_que_falta_del_mismo_producto_no_lo_ubican_dos_veces()
    {
        if (!datos.Disponible) return;
        var una = await Persona("recepcion-una", "recepcion");
        var otra = await Persona("recepcion-otra", "recepcion");
        // Las dos ven «Guardar 10» y lo tocan a la vez: sólo una guarda, la otra recibe lo que falta ahora.
        var respuestas = await Task.WhenAll(
            Mover(una, "PELOTAS", 10, null, "P01-E01-N01", faltaVista: 10),
            Mover(otra, "PELOTAS", 10, null, "P01-E01-N02", faltaVista: 10));
        Assert.Single(respuestas, x => x.IsSuccessStatusCode);
        var rechazo = respuestas.Single(x => !x.IsSuccessStatusCode);
        Assert.Equal("faltaCambio", await Motivo(rechazo));
        Assert.Equal(0m, (await Cuerpo(rechazo)).GetProperty("detalle").GetProperty("falta").GetDecimal());
        Assert.Equal(10m, (await Producto("PELOTAS")).GetProperty("ubicado").GetDecimal());

        // Con la cantidad nueva, guarda. Guardar más de lo que dice Dux no se frena: se avisa con el sobrante.
        await MoverBien(una, "ULTRA102", 4, null, "P01-E01-N01");
        Assert.Equal("faltaCambio", await Motivo(await Mover(otra, "ULTRA102", 10, null, "P01-E01-N02", faltaVista: 10)));
        var bien = await Cuerpo(await Mover(otra, "ULTRA102", 6, null, "P01-E01-N02", faltaVista: 6));
        Assert.Equal(0m, bien.GetProperty("existencia").GetProperty("falta").GetDecimal());
        var demas = await Cuerpo(await Mover(otra, "ULTRA102", 2, null, "P01-E01-N02"));
        Assert.Equal(2m, demas.GetProperty("existencia").GetProperty("sobrante").GetDecimal());
    }

    [Fact]
    public async Task Si_lo_que_falta_cambia_por_Dux_o_un_pedido_el_aviso_no_culpa_a_otra_persona()
    {
        if (!datos.Disponible) return;
        var una = await Persona("recepcion-dux", "recepcion");
        // Se vio «Guardar 10» y, antes de tocarlo, la sincronización con Dux trajo 12 (nadie guardó nada).
        await Dux("PELOTAS", 12);
        var rechazo = await Mover(una, "PELOTAS", 10, null, "P01-E01-N01", faltaVista: 10);
        Assert.Equal("faltaCambio", await Motivo(rechazo));
        var cuerpo = await Cuerpo(rechazo);
        Assert.Equal("Cambió lo que falta ubicar de PEL-3: ahora son 12, no 10. No se guardó nada.", cuerpo.GetProperty("title").GetString());
        Assert.Equal(12m, cuerpo.GetProperty("detalle").GetProperty("falta").GetDecimal());
        Assert.Equal(0m, (await Producto("PELOTAS")).GetProperty("ubicado").GetDecimal());

        // Una venta pagada que sigue en el depósito: Dux ya la descontó (10), pero lo que falta ubicar sigue siendo 12.
        await Dux("PELOTAS", 10);
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Pedidos.Add(new Pedido
            {
                IdTiendaNube = 901, Numero = 901, EstadoTienda = "open", PagoTienda = "paid", Estado = EstadoPedido.PorPreparar,
                Lineas = [new LineaPedido { IdTiendaNube = 1, Sku = "PEL-3", Nombre = "Pelotas", Cantidad = 2, Estado = EstadoLinea.Emparejada, ArticuloId = articulos["PELOTAS"] }],
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal("faltaCambio", await Motivo(await Mover(una, "PELOTAS", 10, null, "P01-E01-N01", faltaVista: 10)));
        var bien = await Mover(una, "PELOTAS", 12, null, "P01-E01-N01", faltaVista: 12);
        Assert.True(bien.IsSuccessStatusCode, await bien.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task No_se_guarda_de_a_varios_lo_confirma_una_persona_y_omite_lo_ubicado_y_lo_Local()
    {
        if (!datos.Disponible) return;
        var encargado = await Persona("encargado-nsg", "encargado");
        var armador = await Persona("armador-nsg", "armador");
        var ids = new[] { articulos["JO002-41.5"], articulos["ULTRA102"], articulos["PELOTAS"] };
        // Sólo con «stock.configurar»: el armador guarda y marca Local, pero no esto.
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PutAsJsonAsync("/api/stock/articulos/no-se-guarda", new { ids, noSeGuarda = true })).StatusCode);

        // Por el nombre se sugiere, pero no se marca nada solo.
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Articulos.Where(a => a.Id == articulos["JO002-41.5"]).ExecuteUpdateAsync(s => s.SetProperty(a => a.Busqueda, "jo002 envio a domicilio 41.5"));
        }
        var sugeridos = await encargado.GetFromJsonAsync<JsonElement>("/api/stock/carga?lista=sugeridos");
        Assert.Equal(1, sugeridos.GetProperty("total").GetInt32());
        Assert.Equal("41.5", sugeridos.GetProperty("articulos")[0].GetProperty("articulo").GetProperty("talle").GetString());
        Assert.False((await Producto("JO002-41.5")).GetProperty("articulo").GetProperty("noSeGuarda").GetBoolean());

        // Uno Local y otro con stock ubicado: no se cambian y vuelven con el motivo.
        Assert.True((await armador.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["ULTRA102"] }, enLocal = true })).IsSuccessStatusCode);
        await MoverBien(admin, "PELOTAS", 2, null, "P01-E01-N01");
        var r = await encargado.PutAsJsonAsync("/api/stock/articulos/no-se-guarda", new { ids, noSeGuarda = true });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var cuerpo = await Cuerpo(r);
        Assert.Equal(1, cuerpo.GetProperty("cambiados").GetInt32());
        var motivos = cuerpo.GetProperty("omitidos").EnumerateArray().ToDictionary(o => o.GetProperty("codigo").GetString()!, o => o.GetProperty("motivo").GetString());
        Assert.Equal(2, motivos.Count);
        Assert.Equal("Está marcado «Local»: es un producto del local.", motivos["ULTRA102"]);
        Assert.Equal("Tiene 2 ubicado en el depósito: retiralo antes.", motivos["PEL-3"]);
        Assert.True((await Producto("JO002-41.5")).GetProperty("articulo").GetProperty("noSeGuarda").GetBoolean());
        Assert.False((await Producto("PELOTAS")).GetProperty("articulo").GetProperty("noSeGuarda").GetBoolean());

        // Queda en la auditoría, con quién fue.
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            var registro = await db.RegistrosAuditoria.AsNoTracking().SingleAsync(x => x.Entidad == "Articulo" && x.EntidadId == articulos["JO002-41.5"].ToString());
            Assert.Equal("encargado-nsg", registro.Usuario);
            Assert.Contains("NoSeGuarda", registro.DetalleJson);
        }

        // Se ven los marcados de cada marca, y se desmarcan.
        var marcados = await encargado.GetFromJsonAsync<JsonElement>("/api/stock/carga?lista=noSeGuarda");
        Assert.Equal(1, marcados.GetProperty("total").GetInt32());
        var locales = await encargado.GetFromJsonAsync<JsonElement>("/api/stock/carga?lista=local");
        Assert.Equal("ULTRA102", locales.GetProperty("articulos")[0].GetProperty("articulo").GetProperty("codigo").GetString());
        Assert.Equal(0, (await encargado.GetFromJsonAsync<JsonElement>("/api/stock/carga?lista=sugeridos")).GetProperty("total").GetInt32());
        var quitar = await Cuerpo(await encargado.PutAsJsonAsync("/api/stock/articulos/no-se-guarda", new { ids = new[] { articulos["JO002-41.5"] }, noSeGuarda = false }));
        Assert.Equal(1, quitar.GetProperty("cambiados").GetInt32());
        Assert.Equal(0, (await encargado.GetFromJsonAsync<JsonElement>("/api/stock/carga?lista=noSeGuarda")).GetProperty("total").GetInt32());
        Assert.False((await Producto("JO002-41.5")).GetProperty("articulo").GetProperty("noSeGuarda").GetBoolean());
    }

    [Fact]
    public async Task Local_y_No_se_guarda_dan_lo_mismo_en_falta_ubicar_el_avance_y_la_conciliacion()
    {
        if (!datos.Disponible) return;
        // Dux 10 de cada uno. JO002-41.5 tiene 3 ubicados; JO002-42, 2 pagados sin retirar. ULTRA102 es Local y PEL-3, «no se guarda».
        await MoverBien(admin, "JO002-41.5", 3, null, "P01-E01-N01");
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Pedidos.Add(new Pedido
            {
                IdTiendaNube = 902, Numero = 902, EstadoTienda = "open", PagoTienda = "paid", Estado = EstadoPedido.PorPreparar,
                Lineas = [new LineaPedido { IdTiendaNube = 1, Sku = "JO002", Nombre = "Joma", Cantidad = 2, Estado = EstadoLinea.Emparejada, ArticuloId = articulos["JO002-42"] }],
            });
            await db.SaveChangesAsync();
        }
        Assert.True((await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["ULTRA102"] }, enLocal = true })).IsSuccessStatusCode);
        Assert.True((await admin.PutAsJsonAsync("/api/stock/articulos/no-se-guarda", new { ids = new[] { articulos["PELOTAS"] }, noSeGuarda = true })).IsSuccessStatusCode);

        var carga = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?lista=faltan&porPagina=100");
        var falta = carga.GetProperty("articulos").EnumerateArray()
            .ToDictionary(a => a.GetProperty("articulo").GetProperty("id").GetGuid(), a => a.GetProperty("falta").GetDecimal());
        var avance = (await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga/avance")).GetProperty("porUbicar");
        var conciliacion = await admin.GetFromJsonAsync<JsonElement>("/api/pedidos/comparacion");
        var sinUbicar = conciliacion.GetProperty("filas").EnumerateArray()
            .ToDictionary(f => f.GetProperty("id").GetGuid(), f => f.GetProperty("porLocalizar").GetDecimal());

        // Lo mismo en los tres lados: ni el Local ni el que no se guarda quedan por ubicar.
        var esperado = new Dictionary<Guid, decimal> { [articulos["JO002-41.5"]] = 7, [articulos["JO002-42"]] = 12 };
        Assert.Equal(esperado, falta);
        Assert.Equal(esperado, sinUbicar);
        Assert.Equal((2, 19m), (avance.GetProperty("productos").GetInt32(), avance.GetProperty("unidades").GetDecimal()));
        var resumen = conciliacion.GetProperty("resumen");
        Assert.Equal((2, 19m), (resumen.GetProperty("sinUbicar").GetInt32(), resumen.GetProperty("unidadesSinUbicar").GetDecimal()));

        // Y al quitarles la marca, los dos vuelven igual a los tres lados.
        Assert.True((await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["ULTRA102"] }, enLocal = false })).IsSuccessStatusCode);
        Assert.True((await admin.PutAsJsonAsync("/api/stock/articulos/no-se-guarda", new { ids = new[] { articulos["PELOTAS"] }, noSeGuarda = false })).IsSuccessStatusCode);
        Assert.Equal(4, (await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?lista=faltan")).GetProperty("total").GetInt32());
        Assert.Equal(39m, (await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga/avance")).GetProperty("porUbicar").GetProperty("unidades").GetDecimal());
        Assert.Equal(39m, (await admin.GetFromJsonAsync<JsonElement>("/api/pedidos/comparacion")).GetProperty("resumen").GetProperty("unidadesSinUbicar").GetDecimal());
    }

    [Fact]
    public async Task Quien_guarda_ve_el_plano_para_elegir_sin_poder_editarlo()
    {
        if (!datos.Disponible) return;
        // Un armador al que se le quitó «deposito.ver»: igual elige la ubicación en el plano de Stock.
        var r = await admin.PostAsJsonAsync("/api/usuarios", new { nombre = "sin-plano", nombreUsuario = "sin-plano", password = Provisoria, perfil = "armador", activo = true, ajustes = new Dictionary<string, bool> { ["deposito.ver"] = false } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var armador = await api.Sesion("sin-plano", Provisoria);
        await MoverBien(admin, "PELOTAS", 2, null, "P01-E02-N02-C01");
        var plano = await armador.GetFromJsonAsync<JsonElement>("/api/stock/plano");
        var opciones = await armador.GetFromJsonAsync<JsonElement>($"/api/stock/plano?articuloId={articulos["PELOTAS"]}");
        Assert.Contains(opciones.GetProperty("productos").EnumerateArray(), a => a.GetProperty("id").GetGuid() == articulos["PELOTAS"]);
        Assert.Contains(opciones.GetProperty("saldos").EnumerateArray(), s => s.GetProperty("cantidad").GetDecimal() == 2m);
        Assert.Empty(opciones.GetProperty("reservadas").EnumerateArray());
        Assert.Equal(4, plano.GetProperty("documento").GetProperty("estanterias").GetArrayLength());
        var ubicaciones = plano.GetProperty("ubicaciones").EnumerateArray().ToList();
        Assert.Equal(lugares.Count, ubicaciones.Count);
        Assert.True(ubicaciones.Single(u => u.GetProperty("codigo").GetString() == "P01-E02-N02-C01").GetProperty("ocupada").GetBoolean());
        Assert.Equal(SectorTenis, ubicaciones.Single(u => u.GetProperty("codigo").GetString() == "SEC-TENIS").GetProperty("sectorId").GetGuid());
        var frente = await armador.GetFromJsonAsync<JsonElement[]>($"/api/stock/lugares?estanteriaId={Modular}");
        Assert.Equal(6, frente!.Length);
        Assert.Equal(2m, frente.Single(l => l.GetProperty("ubicacion").GetProperty("codigo").GetString() == "P01-E02-N02-C01").GetProperty("contenido")[0].GetProperty("cantidad").GetDecimal());

        Assert.Equal(HttpStatusCode.Forbidden, (await armador.GetAsync("/api/deposito")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PutAsJsonAsync("/api/deposito", new { version })).StatusCode);
        // Quien sólo consulta no lo pide.
        var consulta = await Persona("consulta-plano", "consulta");
        Assert.Equal(HttpStatusCode.Forbidden, (await consulta.GetAsync("/api/stock/plano")).StatusCode);
        // El frente de un mueble sí: es sólo lectura (stock.ver) y lo usa el minimapa del pedido.
        Assert.Equal(6, (await consulta.GetFromJsonAsync<JsonElement[]>($"/api/stock/lugares?estanteriaId={Modular}"))!.Length);
    }

    [Fact]
    public async Task Conciliacion_separa_faltantes_sobrantes_y_pendientes_sin_ajustar()
    {
        if (!datos.Disponible) return;
        var id=articulos["PELOTAS"];
        var url="/api/pedidos/comparacion";
        var uno="P01-E01-N01";
        var dos="P01-E01-N02";
        await MoverBien(admin,"PELOTAS",3,null,uno);
        var revision=await MoverBien(admin,"PELOTAS",2,null,dos);
        foreach (var (lugar,n) in new[]{(uno,2),(dos,3)})
            (await admin.PostAsJsonAsync("/api/stock/conteos",new {articuloId=id,ubicacionId=lugares[lugar],cantidad=n,
                revisionStock=revision,idLectura=Guid.NewGuid()})).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/stock/articulos/{id}/clasificacion",new {marca="Cancha",categoria="Juego"})).EnsureSuccessStatusCode();
        var pagina=await admin.GetFromJsonAsync<JsonElement>(url+"?tipo=fisico&marca=Cancha&categoria=Juego&buscar=PEL-3&exportar=true");
        var fila=Assert.Single(pagina.GetProperty("filas").EnumerateArray());
        Assert.Equal(5,fila.GetProperty("porLocalizar").GetDecimal());
        Assert.Equal(5,fila.GetProperty("verificado").GetDecimal());
        Assert.Equal(1,fila.GetProperty("faltanteFisico").GetDecimal());
        Assert.Equal(1,fila.GetProperty("sobranteFisico").GetDecimal());
        Assert.NotEqual(JsonValueKind.Null,fila.GetProperty("ultimoConteo").ValueKind);
        var ruta=$"{url}/{id}/revision";
        (await admin.PostAsJsonAsync(ruta,new {resolver=false,nota="Revisar ambos niveles"})).EnsureSuccessStatusCode();
        Assert.Single((await admin.GetFromJsonAsync<JsonElement>(url+"?tipo=reconteo")).GetProperty("filas").EnumerateArray());
        (await admin.PostAsJsonAsync(ruta,new {resolver=true,nota="Se identificó un error de ubicación"})).EnsureSuccessStatusCode();
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>(url+"?tipo=reconteo")).GetProperty("filas").EnumerateArray());
        Assert.Equal(3,await Saldo(uno,"PELOTAS"));
        Assert.Equal(2,await Saldo(dos,"PELOTAS"));
    }

    [Fact]
    public async Task Progreso_parcial_conteos_y_reintentos_conservan_saldos()
    {
        if (!datos.Disponible) return;
        var id=articulos["PELOTAS"];
        var uno=lugares["P01-E01-N01"];
        var dos=lugares["P01-E01-N02"];
        var url=$"/api/stock/articulos/{id}";
        async Task<JsonElement> Leer() => await admin.GetFromJsonAsync<JsonElement>(url);
        var inicial=await Leer();
        Assert.Equal(0,inicial.GetProperty("verificado").GetDecimal());
        Assert.Equal(10,inicial.GetProperty("pendiente").GetDecimal());
        var entrada=new {articuloId=id,cantidad=3,haciaId=uno,revisionStock=0,idLectura=Guid.NewGuid()};
        (await admin.PostAsJsonAsync("/api/stock/movimientos",entrada)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/stock/movimientos",entrada)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync("/api/stock/movimientos",
            entrada with {idLectura=Guid.NewGuid()})).StatusCode);
        var revision=(await Leer()).GetProperty("revisionStock").GetInt64();
        var conteo=new {articuloId=id,ubicacionId=uno,cantidad=2,revisionStock=revision,idLectura=Guid.NewGuid()};
        (await admin.PostAsJsonAsync("/api/stock/conteos",conteo)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/stock/conteos",conteo)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync("/api/stock/conteos",conteo with {cantidad=4})).StatusCode);
        await MoverBien(admin,"PELOTAS",2,null,"P01-E01-N02");
        var parcial=await Leer();
        Assert.Equal(2,parcial.GetProperty("verificado").GetDecimal());
        Assert.Equal(2,parcial.GetProperty("sinVerificar").GetDecimal());
        Assert.Equal(5,parcial.GetProperty("pendiente").GetDecimal());
        Assert.Equal(-5,parcial.GetProperty("diferencia").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync("/api/stock/conteos",conteo with {ubicacionId=dos,idLectura=Guid.NewGuid()})).StatusCode);
        await MoverBien(admin,"PELOTAS",1,"P01-E01-N01","P01-E01-N02");
        Assert.Equal(0,(await Leer()).GetProperty("verificado").GetDecimal());
        var actual=(await Leer()).GetProperty("revisionStock").GetInt64();
        var cero=conteo with {cantidad=0,revisionStock=actual,idLectura=Guid.NewGuid()};
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsJsonAsync("/api/stock/conteos",
            new {cero.articuloId,cero.ubicacionId,cero.revisionStock,cero.idLectura})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync("/api/stock/conteos",
            new {cero.articuloId,cero.ubicacionId,cero.cantidad,cero.revisionStock,cero.idLectura,sectorId=Guid.NewGuid()})).StatusCode);
        (await admin.PostAsJsonAsync("/api/stock/conteos",cero)).EnsureSuccessStatusCode();
        Assert.Equal(3,(await Leer()).GetProperty("sinVerificar").GetDecimal());
        (await admin.PutAsJsonAsync(url+"/clasificacion",new {marca="Local",categoria="Deporte"})).EnsureSuccessStatusCode();
        var pagina=await admin.GetFromJsonAsync<JsonElement>("/api/stock/progreso?marca=Local&categoria=Deporte&producto=pel-3");
        Assert.Equal(5,pagina.GetProperty("filas")[0].GetProperty("ubicado").GetDecimal());
        await using var scope=api.Services.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2,await db.RegistrosAuditoria.CountAsync(r=>r.Accion=="Conteo físico" && r.EntidadId==id.ToString()));
    }

    [Fact]
    public async Task Una_lectura_repetida_por_un_corte_no_se_registra_dos_veces()
    {
        if (!datos.Disponible) return;
        var armador = await Persona("armador-wifi", "armador");
        var lectura = Guid.NewGuid();
        var primera = await Mover(armador, "PELOTAS", 2, null, "P01-E01-N01", idLectura: lectura);
        Assert.True(primera.IsSuccessStatusCode, await primera.Content.ReadAsStringAsync());
        // La respuesta se perdió: la web reintenta con el mismo identificador, dos veces y a la vez.
        var reintentos = await Task.WhenAll(Mover(armador, "PELOTAS", 2, null, "P01-E01-N01", idLectura: lectura), Mover(armador, "PELOTAS", 2, null, "P01-E01-N01", idLectura: lectura));
        foreach (var r in reintentos)
        {
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
            var cuerpo = await Cuerpo(r);
            Assert.Equal((await Cuerpo(primera)).GetProperty("id").GetInt64(), cuerpo.GetProperty("id").GetInt64());
            Assert.True(cuerpo.GetProperty("repetido").GetBoolean());
            Assert.Equal(2, cuerpo.GetProperty("hacia").GetProperty("saldo").GetDecimal());
        }
        Assert.False((await Cuerpo(primera)).GetProperty("repetido").GetBoolean());
        Assert.Equal(2, await Saldo("P01-E01-N01", "PELOTAS"));
        // El mismo identificador con otro contenido es un error, no un movimiento nuevo.
        Assert.Equal("lecturaRepetida", await Motivo(await Mover(armador, "PELOTAS", 3, null, "P01-E01-N01", idLectura: lectura)));
        // Otra lectura del mismo producto sí suma.
        await MoverBien(armador, "PELOTAS", 2, null, "P01-E01-N01", idLectura: Guid.NewGuid());
        Assert.Equal(4, await Saldo("P01-E01-N01", "PELOTAS"));
        await using var alcance = api.Services.CreateAsyncScope();
        Assert.Equal(1, await alcance.ServiceProvider.GetRequiredService<AppDbContext>().Movimientos.CountAsync(m => m.IdLectura == lectura));
    }

    [Fact]
    public async Task Dos_personas_retirando_lo_ultimo_a_la_vez_sale_una_sola_vez()
    {
        if (!datos.Disponible) return;
        var una = await Persona("armador-a", "armador");
        var otra = await Persona("armador-b", "armador");
        for (var vuelta = 0; vuelta < 5; vuelta++)
        {
            await MoverBien(admin, "PELOTAS", 1, null, "P01-E01-N01");
            var respuestas = await Task.WhenAll(Mover(una, "PELOTAS", 1, "P01-E01-N01", null), Mover(otra, "PELOTAS", 1, "P01-E01-N01", null));
            Assert.Single(respuestas, r => r.IsSuccessStatusCode);
            Assert.Equal("saldo", await Motivo(Assert.Single(respuestas, r => !r.IsSuccessStatusCode)));
            Assert.Equal(0, await Saldo("P01-E01-N01", "PELOTAS"));
        }
    }

    [Fact]
    public async Task Se_deshace_un_movimiento_propio_dentro_de_los_minutos_y_una_sola_vez()
    {
        if (!datos.Disponible) return;
        var armador = await Persona("armador-desh", "armador");
        var otro = await Persona("armador-otro", "armador");
        await MoverBien(armador, "PELOTAS", 4, null, "P01-E01-N01");
        var mover = await MoverBien(armador, "PELOTAS", 3, "P01-E01-N01", "P01-E01-N02");

        Assert.Equal("ajeno", await Motivo(await otro.PostAsync($"/api/stock/movimientos/{mover}/deshacer", null)));
        var deshacer = await armador.PostAsync($"/api/stock/movimientos/{mover}/deshacer", null);
        Assert.True(deshacer.IsSuccessStatusCode, await deshacer.Content.ReadAsStringAsync());
        Assert.Equal(4, await Saldo("P01-E01-N01", "PELOTAS"));
        Assert.Equal(0, await Saldo("P01-E01-N02", "PELOTAS"));
        Assert.Equal("deshecho", await Motivo(await armador.PostAsync($"/api/stock/movimientos/{mover}/deshacer", null)));
        var inverso = (await Cuerpo(deshacer)).GetProperty("id").GetInt64();
        Assert.Equal("deshacer", await Motivo(await armador.PostAsync($"/api/stock/movimientos/{inverso}/deshacer", null)));

        var propios = await armador.GetFromJsonAsync<JsonElement[]>("/api/stock/movimientos?mios=true");
        Assert.Equal(3, propios!.Length);
        Assert.True(propios.Single(m => m.GetProperty("id").GetInt64() == mover).GetProperty("deshecho").GetBoolean());
        Assert.False(propios.Single(m => m.GetProperty("id").GetInt64() == inverso).GetProperty("puedeDeshacer").GetBoolean());

        // Uno viejo ya no: se corrige con otro movimiento.
        long viejo;
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            var yo = await db.Usuarios.Where(u => u.NombreUsuario == "armador-desh").Select(u => u.Id).SingleAsync();
            var m = new Movimiento
            {
                FechaHora = DateTimeOffset.UtcNow.AddMinutes(-11),
                UsuarioId = yo,
                Usuario = "armador-desh",
                ArticuloId = articulos["PELOTAS"],
                Cantidad = 1,
                HaciaId = lugares["P01-E01-N03"],
                Motivo = MotivoMovimiento.Guardar,
            };
            db.Movimientos.Add(m);
            await db.SaveChangesAsync();
            viejo = m.Id;
        }
        Assert.Equal("tarde", await Motivo(await armador.PostAsync($"/api/stock/movimientos/{viejo}/deshacer", null)));
    }

    [Fact]
    public async Task No_se_quita_una_ubicacion_con_stock_aunque_venga_la_confirmacion()
    {
        if (!datos.Disponible) return;
        await MoverBien(admin, "ULTRA102", 1.5m, null, "P01-E01-N03");
        var r = await GuardarPlano(Plano(nivelesRack: 2), confirmar: true);
        Assert.Equal("stock", await Motivo(r));
        var bloqueada = Assert.Single((await Cuerpo(r)).GetProperty("stock").EnumerateArray());
        Assert.Equal(("P01-E01-N03", "ULTRA102", 1.5m), (bloqueada.GetProperty("codigo").GetString(), bloqueada.GetProperty("articulo").GetString(), bloqueada.GetProperty("cantidad").GetDecimal()));
        Assert.Equal(version, (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("version").GetInt32());

        // Vacía, se quita; y en una ubicación inactiva ya no se guarda.
        await MoverBien(admin, "ULTRA102", 1.5m, "P01-E01-N03", "P01-E01-N01");
        version = await GuardarBien(Plano(nivelesRack: 2), confirmar: true);
        Assert.Equal("inactiva", await Motivo(await Mover(admin, "ULTRA102", 1, null, "P01-E01-N03")));
        Assert.Equal("inactiva", (await admin.GetFromJsonAsync<JsonElement>("/api/stock/lectura?codigo=P01-E01-N03")).GetProperty("tipo").GetString());
    }

    [Fact]
    public async Task Renumerar_con_stock_pide_confirmacion_y_el_stock_sigue_en_la_misma_ubicacion()
    {
        if (!datos.Disponible) return;
        await MoverBien(admin, "JO002-42", 2, null, "P01-E01-N02");
        await MoverBien(admin, "PELOTAS", 6, null, "CUARENTENA");
        var idRack = lugares["P01-E01-N02"];
        var idZona = lugares["CUARENTENA"];

        var r = await GuardarPlano(Plano(pasilloRack: 2, codigoZona: "CUARENTENA-2"), confirmar: false);
        Assert.Equal("reimprimir", await Motivo(r));
        var stock = (await Cuerpo(r)).GetProperty("stock").EnumerateArray()
            .Select(s => (s.GetProperty("codigo").GetString(), s.GetProperty("nuevo").GetString(), s.GetProperty("cantidad").GetDecimal())).OrderBy(s => s.Item1).ToList();
        Assert.Equal([("CUARENTENA", "CUARENTENA-2", 6m), ("P01-E01-N02", "P02-E01-N02", 2m)], stock);

        version = await GuardarBien(Plano(pasilloRack: 2, codigoZona: "CUARENTENA-2"), confirmar: true);
        lugares = await Activas();
        Assert.Equal(idRack, lugares["P02-E01-N02"]);
        Assert.Equal(idZona, lugares["CUARENTENA-2"]);
        Assert.Equal(2, await Saldo("P02-E01-N02", "JO002-42"));
        Assert.Equal(6, await Saldo("CUARENTENA-2", "PELOTAS"));
        await MoverBien(admin, "JO002-42", 2, "P02-E01-N02", null);
    }

    [Fact]
    public async Task La_ubicacion_fija_va_primera_y_se_limpia_si_la_ubicacion_desaparece()
    {
        if (!datos.Disponible) return;
        var encargado = await Persona("encargado-fija", "encargado");
        async Task<HttpResponseMessage> Configurar(string articulo, string? fija, bool noSeGuarda = false) =>
            await encargado.PutAsJsonAsync($"/api/stock/articulos/{articulos[articulo]}/configuracion", new { ubicacionFijaId = fija is null ? (Guid?)null : lugares[fija], noSeGuarda });

        // Cualquier lugar sirve de ubicación fija, también una zona.
        Assert.Equal(HttpStatusCode.OK, (await Configurar("JO002-41.5", "CUARENTENA")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Configurar("JO002-41.5", "P01-E03-N02-C01")).StatusCode);
        await MoverBien(admin, "JO002-41.5", 1, null, "P01-E01-N01");
        var producto = await admin.GetFromJsonAsync<JsonElement>($"/api/stock/articulos/{articulos["JO002-41.5"]}");
        var lista = producto.GetProperty("ubicaciones").EnumerateArray().ToList();
        Assert.Equal(("P01-E03-N02-C01", true, 0m), (lista[0].GetProperty("ubicacion").GetProperty("codigo").GetString(), lista[0].GetProperty("fija").GetBoolean(), lista[0].GetProperty("cantidad").GetDecimal()));
        Assert.Equal("P01-E01-N01", lista[1].GetProperty("ubicacion").GetProperty("codigo").GetString());

        // El nivel 2 del mueble de cajones desaparece: está vacío, pero se avisa y la fija queda sin poner.
        var r = await GuardarPlano(Plano(nivelesCajones: 1), confirmar: false);
        Assert.Equal("reimprimir", await Motivo(r));
        Assert.Equal("P01-E03-N02-C01", (await Cuerpo(r)).GetProperty("fijas")[0].GetProperty("ubicacion").GetString());
        version = await GuardarBien(Plano(nivelesCajones: 1), confirmar: true);
        producto = await admin.GetFromJsonAsync<JsonElement>($"/api/stock/articulos/{articulos["JO002-41.5"]}");
        Assert.Equal(JsonValueKind.Null, producto.GetProperty("articulo").GetProperty("ubicacionFija").ValueKind);
        Assert.Single(producto.GetProperty("ubicaciones").EnumerateArray());
    }

    [Fact]
    public async Task Lo_que_no_se_guarda_no_entra_al_deposito()
    {
        if (!datos.Disponible) return;
        var encargado = await Persona("encargado-nsg", "encargado");
        var url = $"/api/stock/articulos/{articulos["PELOTAS"]}/configuracion";
        await MoverBien(admin, "PELOTAS", 1, null, "P01-E01-N01");
        Assert.Equal("conStock", await Motivo(await encargado.PutAsJsonAsync(url, new { ubicacionFijaId = (Guid?)null, noSeGuarda = true })));
        Assert.Equal(HttpStatusCode.BadRequest, (await encargado.PutAsJsonAsync(url, new { ubicacionFijaId = lugares["P01-E01-N01"], noSeGuarda = true })).StatusCode);
        await MoverBien(admin, "PELOTAS", 1, "P01-E01-N01", null);
        Assert.Equal(HttpStatusCode.OK, (await encargado.PutAsJsonAsync(url, new { ubicacionFijaId = (Guid?)null, noSeGuarda = true })).StatusCode);
        Assert.Equal("noSeGuarda", await Motivo(await Mover(admin, "PELOTAS", 1, null, "P01-E01-N01")));

        await using var alcance = api.Services.CreateAsyncScope();
        var auditoria = await alcance.ServiceProvider.GetRequiredService<AppDbContext>().RegistrosAuditoria.AsNoTracking()
            .Where(a => a.Entidad == "Articulo" && a.EntidadId == articulos["PELOTAS"].ToString()).ToListAsync();
        Assert.Contains(auditoria, a => a.DetalleJson!.Contains("NoSeGuarda") && a.Usuario == "encargado-nsg");
    }

    // ——— Local hecho fácil ———

    private Task<HttpResponseMessage> AlLocal(HttpClient c, string articulo, Guid lectura) =>
        c.PostAsJsonAsync("/api/stock/local/marcar", new { articuloId = articulos[articulo], idLectura = lectura });

    private Task<HttpResponseMessage> PasarAlLocal(HttpClient c, string articulo, string desde, decimal cantidad, Guid lectura) =>
        c.PostAsJsonAsync("/api/stock/local/pasar", new { articuloId = articulos[articulo], ubicacionId = lugares[desde], cantidad, idLectura = lectura });

    private async Task<Articulo> EnLaBase(string articulo)
    {
        await using var alcance = api.Services.CreateAsyncScope();
        return await alcance.ServiceProvider.GetRequiredService<AppDbContext>().Articulos.AsNoTracking().SingleAsync(a => a.Id == articulos[articulo]);
    }

    [Fact]
    public async Task Guardar_en_el_LOCAL_marca_muchos_seguidos_sin_cantidad_con_Deshacer_y_reintentos()
    {
        if (!datos.Disponible) return;
        var armador = await Persona("armador-al-local", "armador");
        var consulta = await Persona("consulta-al-local", "consulta");
        Assert.Equal(HttpStatusCode.Forbidden, (await AlLocal(consulta, "PELOTAS", Guid.NewGuid())).StatusCode);

        // Se escanean varios seguidos: quedan marcados, sin ubicación ni cantidad, y con la fecha.
        var lecturas = new Dictionary<string, Guid> { ["PELOTAS"] = Guid.NewGuid(), ["ULTRA102"] = Guid.NewGuid(), ["JO002-42"] = Guid.NewGuid() };
        foreach (var (clave, lectura) in lecturas)
        {
            var r = await Cuerpo(await AlLocal(armador, clave, lectura));
            Assert.False(r.GetProperty("repetido").GetBoolean());
            Assert.False(r.GetProperty("yaEstaba").GetBoolean());
            Assert.True(r.GetProperty("vista").GetProperty("articulo").GetProperty("enLocal").GetBoolean());
        }
        Assert.NotNull((await EnLaBase("PELOTAS")).EnLocalDesde);
        await using (var alcance = api.Services.CreateAsyncScope())
            Assert.Equal(0, await alcance.ServiceProvider.GetRequiredService<AppDbContext>().Movimientos.CountAsync());

        // Un corte: el reintento con la misma lectura contesta lo mismo y no se registra dos veces.
        var otra = await Cuerpo(await AlLocal(armador, "PELOTAS", lecturas["PELOTAS"]));
        Assert.True(otra.GetProperty("repetido").GetBoolean());
        Assert.Equal("lecturaRepetida", await Motivo(await AlLocal(armador, "ULTRA102", lecturas["PELOTAS"])));
        // Volver a escanear uno marcado no cambia nada, y su Deshacer no le quita la marca.
        var yaEstaba = Guid.NewGuid();
        Assert.True((await Cuerpo(await AlLocal(armador, "PELOTAS", yaEstaba))).GetProperty("yaEstaba").GetBoolean());
        Assert.False((await Cuerpo(await armador.PostAsJsonAsync("/api/stock/local/deshacer", new { idLectura = yaEstaba }))).GetProperty("quitada").GetBoolean());
        Assert.True((await EnLaBase("PELOTAS")).EnLocal);

        // Deshacer quita la marca que puso esa lectura, una sola vez.
        var deshacer = new { idLectura = lecturas["ULTRA102"] };
        Assert.True((await Cuerpo(await armador.PostAsJsonAsync("/api/stock/local/deshacer", deshacer))).GetProperty("quitada").GetBoolean());
        Assert.True((await Cuerpo(await armador.PostAsJsonAsync("/api/stock/local/deshacer", deshacer))).GetProperty("repetido").GetBoolean());
        var ultra = await EnLaBase("ULTRA102");
        Assert.False(ultra.EnLocal);
        Assert.Null(ultra.EnLocalDesde);

        // Si alguien cambió la marca después, Deshacer no la toca.
        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["JO002-42"] }, enLocal = false });
        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["JO002-42"] }, enLocal = true });
        Assert.False((await Cuerpo(await armador.PostAsJsonAsync("/api/stock/local/deshacer", new { idLectura = lecturas["JO002-42"] }))).GetProperty("quitada").GetBoolean());
        Assert.True((await EnLaBase("JO002-42")).EnLocal);

        // Lo que no se guarda no es del local.
        await admin.PutAsJsonAsync($"/api/stock/articulos/{articulos["JO002-41.5"]}/configuracion", new { ubicacionFijaId = (Guid?)null, noSeGuarda = true });
        Assert.Equal("noSeGuarda", await Motivo(await AlLocal(armador, "JO002-41.5", Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.NotFound, (await armador.PostAsJsonAsync("/api/stock/local/deshacer", new { idLectura = Guid.NewGuid() })).StatusCode);
    }

    [Fact]
    public async Task Pasar_al_local_retira_y_marca_en_una_operacion_y_un_corte_de_wifi_no_retira_dos_veces()
    {
        if (!datos.Disponible) return;
        var armador = await Persona("armador-pasar", "armador");
        await MoverBien(admin, "PELOTAS", 5, null, "P01-E01-N01");
        Assert.Equal(5m, (await Producto("PELOTAS")).GetProperty("falta").GetDecimal());

        var lectura = Guid.NewGuid();
        var primera = await PasarAlLocal(armador, "PELOTAS", "P01-E01-N01", 2, lectura);
        Assert.True(primera.IsSuccessStatusCode, await primera.Content.ReadAsStringAsync());
        var cuerpo = await Cuerpo(primera);
        Assert.Equal(3m, cuerpo.GetProperty("quedan").GetDecimal());
        // Dux 10, ubicado 3: en el local hay 7 y no falta ubicar nada.
        Assert.Equal(7m, cuerpo.GetProperty("vista").GetProperty("local").GetProperty("cantidad").GetDecimal());
        Assert.Equal(3m, await Saldo("P01-E01-N01", "PELOTAS"));
        Assert.Equal(0m, (await Producto("PELOTAS")).GetProperty("falta").GetDecimal());

        // La respuesta se perdió por el wifi: dos reintentos a la vez con la misma lectura no retiran de nuevo.
        var reintentos = await Task.WhenAll(PasarAlLocal(armador, "PELOTAS", "P01-E01-N01", 2, lectura), PasarAlLocal(armador, "PELOTAS", "P01-E01-N01", 2, lectura));
        foreach (var r in reintentos)
        {
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
            Assert.True((await Cuerpo(r)).GetProperty("repetido").GetBoolean());
        }
        Assert.Equal(3m, await Saldo("P01-E01-N01", "PELOTAS"));
        Assert.Equal("lecturaRepetida", await Motivo(await PasarAlLocal(armador, "PELOTAS", "P01-E01-N01", 1, lectura)));

        // No se pasa más de lo que hay, ni nada si no hay; el saldo sigue siendo la suma de los movimientos.
        Assert.Equal(HttpStatusCode.Conflict, (await PasarAlLocal(armador, "PELOTAS", "P01-E01-N01", 4, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PasarAlLocal(armador, "ULTRA102", "P01-E01-N01", 1, Guid.NewGuid())).StatusCode);
        Assert.False((await EnLaBase("ULTRA102")).EnLocal);
        Assert.Equal(HttpStatusCode.BadRequest, (await PasarAlLocal(armador, "PELOTAS", "P01-E01-N01", 0, Guid.NewGuid())).StatusCode);
        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        var movimiento = await db.Movimientos.AsNoTracking().SingleAsync(m => m.IdLectura == lectura);
        Assert.Equal((2m, (Guid?)null, "Pasó al local"), (movimiento.Cantidad, movimiento.HaciaId, movimiento.Nota));
        Assert.Equal(1, await db.RegistrosAuditoria.CountAsync(r => r.Accion == Api.Features.Stock.LocalStock.Pasado && r.DetalleJson.Contains(lectura.ToString())));
    }

    [Fact]
    public async Task La_seccion_Local_muestra_lo_de_Dux_lo_del_deposito_y_desde_cuando_con_filtros()
    {
        if (!datos.Disponible) return;
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Articulos.Where(a => a.Id == articulos["PELOTAS"]).ExecuteUpdateAsync(s => s.SetProperty(a => a.MarcaLocal, "Head").SetProperty(a => a.CategoriaLocal, "Pelotas"));
            await db.Articulos.Where(a => a.Id == articulos["ULTRA102"]).ExecuteUpdateAsync(s => s.SetProperty(a => a.MarcaLocal, "Bullpadel").SetProperty(a => a.CategoriaLocal, "Paletas"));
        }
        await MoverBien(admin, "PELOTAS", 4, null, "P01-E01-N01");
        await PasarAlLocal(admin, "PELOTAS", "P01-E01-N01", 1, Guid.NewGuid());
        await AlLocal(admin, "ULTRA102", Guid.NewGuid());
        var consulta = await Persona("consulta-seccion", "consulta");

        var todo = await consulta.GetFromJsonAsync<JsonElement>("/api/stock/local");
        Assert.Equal(2, todo.GetProperty("total").GetInt32());
        Assert.Equal(["Bullpadel", "Head"], todo.GetProperty("marcas").EnumerateArray().Select(m => m.GetString()!));
        var pelotas = todo.GetProperty("filas").EnumerateArray().Single(f => f.GetProperty("articulo").GetProperty("codigo").GetString() == "PEL-3");
        Assert.Equal(7m, pelotas.GetProperty("local").GetProperty("cantidad").GetDecimal());
        Assert.Equal(3m, pelotas.GetProperty("ubicado").GetDecimal());
        Assert.Equal(("P01-E01-N01", 3m), (pelotas.GetProperty("ubicaciones")[0].GetProperty("codigo").GetString(), pelotas.GetProperty("ubicaciones")[0].GetProperty("cantidad").GetDecimal()));
        Assert.True(pelotas.GetProperty("desde").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5));

        Assert.Equal("PEL-3", (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/local?deposito=con")).GetProperty("filas")[0].GetProperty("articulo").GetProperty("codigo").GetString());
        Assert.Equal("ULTRA102", (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/local?deposito=sin")).GetProperty("filas")[0].GetProperty("articulo").GetProperty("codigo").GetString());
        Assert.Equal(1, (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/local?marca=Bullpadel")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/local?categoria=Pelotas")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/local?buscar=779000001021")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/local?buscar=ultra")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Falta_ubicar_filtra_los_que_tienen_hasta_N_unidades()
    {
        if (!datos.Disponible) return;
        await Dux("PELOTAS", 2);
        await Dux("ULTRA102", 3);
        // JO002-41.5 y JO002-42 tienen 10.
        var pocos = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?hasta=3&porPagina=100");
        Assert.Equal(["PEL-3", "ULTRA102"], pocos.GetProperty("articulos").EnumerateArray().Select(a => a.GetProperty("articulo").GetProperty("codigo").GetString()!).Order());
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?hasta=2")).GetProperty("total").GetInt32());
        Assert.Equal(4, (await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga")).GetProperty("total").GetInt32());
        // Lo que falta, no lo que hay: con 1 ubicado, ULTRA102 entra en «hasta 2».
        await MoverBien(admin, "ULTRA102", 1, null, "P01-E01-N01");
        Assert.Equal(2, (await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?hasta=2")).GetProperty("total").GetInt32());
    }

    // ——— Productos que nunca se exhibieron ———

    [Fact]
    public async Task La_primera_y_la_ultima_vez_en_el_local_se_conservan_al_quitar_la_marca_y_Deshacer_no_cuenta()
    {
        if (!datos.Disponible) return;
        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["PELOTAS"] }, enLocal = true });
        var primera = (await EnLaBase("PELOTAS")).PrimeraVezLocal;
        Assert.NotNull(primera);
        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["PELOTAS"] }, enLocal = false });
        var quitada = await EnLaBase("PELOTAS");
        Assert.Equal((false, primera), (quitada.EnLocal, quitada.PrimeraVezLocal));
        Assert.Equal(primera, quitada.UltimaVezLocal);
        // Otra vez, ahora guardado en el LOCAL: la última cambia, la primera no.
        await AlLocal(admin, "PELOTAS", Guid.NewGuid());
        var otra = await EnLaBase("PELOTAS");
        Assert.Equal(primera, otra.PrimeraVezLocal);
        Assert.True(otra.UltimaVezLocal > primera);
        // Una lectura por error que se deshace no cuenta como exhibido.
        var error = Guid.NewGuid();
        await AlLocal(admin, "ULTRA102", error);
        Assert.NotNull((await EnLaBase("ULTRA102")).PrimeraVezLocal);
        await admin.PostAsJsonAsync("/api/stock/local/deshacer", new { idLectura = error });
        var deshecho = await EnLaBase("ULTRA102");
        Assert.Equal(((DateTimeOffset?)null, (DateTimeOffset?)null), (deshecho.PrimeraVezLocal, deshecho.UltimaVezLocal));
        // Pasar al local también cuenta.
        await MoverBien(admin, "JO002-41.5", 2, null, "P01-E01-N01");
        await PasarAlLocal(admin, "JO002-41.5", "P01-E01-N01", 1, Guid.NewGuid());
        Assert.NotNull((await EnLaBase("JO002-41.5")).PrimeraVezLocal);
    }

    [Fact]
    public async Task Lo_anterior_se_completa_desde_la_auditoria()
    {
        if (!datos.Disponible) return;
        var (antes, despues) = (DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddDays(-10));
        var error = Guid.NewGuid();
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            RegistroAuditoria R(string articulo, DateTimeOffset cuando, string accion, string detalle) => new()
            {
                FechaHora = cuando, Usuario = "prueba", Accion = accion, Entidad = "Articulo", EntidadId = articulos[articulo].ToString(), DetalleJson = detalle,
            };
            db.RegistrosAuditoria.AddRange(
                R("PELOTAS", antes, "Cambio", """{"EnLocal":{"antes":false,"ahora":true}}"""),
                R("PELOTAS", antes.AddDays(5), "Cambio", """{"EnLocal":{"antes":true,"ahora":false}}"""),
                R("PELOTAS", despues, "Pasó al local", """{"idLectura":"x","yaEstaba":false,"EnLocal":{"antes":false,"ahora":true}}"""),
                // Quitar la marca no es exhibir; una lectura deshecha tampoco.
                R("ULTRA102", antes, "Cambio", """{"EnLocal":{"antes":true,"ahora":false}}"""),
                R("JO002-42", antes, "Guardado en el local", $$$"""{"idLectura":"{{{error}}}","yaEstaba":false,"EnLocal":{"antes":false,"ahora":true}}"""),
                R("JO002-42", antes.AddMinutes(1), "Deshecho: guardado en el local", $$$"""{"idLectura":"{{{error}}}","quitada":true,"EnLocal":{"antes":true,"ahora":false}}"""));
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(Api.Features.Stock.NuncaExhibidos.SqlCompletar);
        }
        var pelotas = await EnLaBase("PELOTAS");
        Assert.Equal(antes.ToUnixTimeSeconds(), pelotas.PrimeraVezLocal!.Value.ToUnixTimeSeconds());
        Assert.Equal(despues.ToUnixTimeSeconds(), pelotas.UltimaVezLocal!.Value.ToUnixTimeSeconds());
        Assert.Null((await EnLaBase("ULTRA102")).PrimeraVezLocal);
        Assert.Null((await EnLaBase("JO002-42")).PrimeraVezLocal);
    }

    [Fact]
    public async Task Los_que_nunca_se_exhibieron_se_agrupan_por_codigo_con_stock_ubicacion_y_filtros()
    {
        if (!datos.Disponible) return;
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Articulos.Where(a => a.Codigo == "JO002").ExecuteUpdateAsync(s => s.SetProperty(a => a.MarcaLocal, "Joma").SetProperty(a => a.CategoriaLocal, "Zapatillas"));
            await db.Articulos.Where(a => a.Codigo == "ULTRA102").ExecuteUpdateAsync(s => s.SetProperty(a => a.MarcaLocal, "Bullpadel"));
            db.Articulos.Add(new Articulo { Codigo = "SINSTOCK", Nombre = "Sin stock", Stock = 0, Busqueda = "sinstock" });
            await db.SaveChangesAsync();
        }
        await MoverBien(admin, "JO002-42", 3, null, "P01-E01-N01");
        var consulta = await Persona("consulta-exhibidos", "consulta");
        var lista = await consulta.GetFromJsonAsync<JsonElement>("/api/stock/nunca-exhibidos");
        Assert.NotEqual(JsonValueKind.Null, lista.GetProperty("registroDesde").ValueKind);
        var codigos = lista.GetProperty("modelos").EnumerateArray().Select(m => m.GetProperty("codigo").GetString()!).ToList();
        Assert.Equal(["JO002", "PEL-3", "ULTRA102"], codigos.Order());
        var jo = lista.GetProperty("modelos").EnumerateArray().Single(m => m.GetProperty("codigo").GetString() == "JO002");
        Assert.Equal((20m, 3m, "Joma", "Zapatillas"), (jo.GetProperty("cantidad").GetDecimal(), jo.GetProperty("ubicado").GetDecimal(), jo.GetProperty("marca").GetString(), jo.GetProperty("categoria").GetString()));
        Assert.Equal("P01-E01-N01", jo.GetProperty("ubicaciones")[0].GetProperty("codigo").GetString());
        // El detalle por variante.
        var variantes = jo.GetProperty("variantes").EnumerateArray().ToList();
        Assert.Equal(2, variantes.Count);
        Assert.Equal(3m, variantes.Single(v => v.GetProperty("articulo").GetProperty("talle").GetString() == "42").GetProperty("ubicado").GetDecimal());

        // Filtros.
        Assert.Equal(1, (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/nunca-exhibidos?marca=Joma")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/nunca-exhibidos?categoria=Zapatillas")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await consulta.GetFromJsonAsync<JsonElement>("/api/stock/nunca-exhibidos?buscar=ultra")).GetProperty("total").GetInt32());
        // Por el código de barras de un talle se ve el modelo entero.
        var porBarras = await consulta.GetFromJsonAsync<JsonElement>("/api/stock/nunca-exhibidos?buscar=779000000415");
        Assert.Equal(2, porBarras.GetProperty("modelos")[0].GetProperty("variantes").GetArrayLength());

        // Se exhibe un talle: el modelo cuenta como exhibido, aunque después se quite la marca.
        await AlLocal(admin, "JO002-41.5", Guid.NewGuid());
        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["JO002-41.5"] }, enLocal = false });
        var despues = await consulta.GetFromJsonAsync<JsonElement>("/api/stock/nunca-exhibidos");
        Assert.DoesNotContain(despues.GetProperty("modelos").EnumerateArray(), m => m.GetProperty("codigo").GetString() == "JO002");
    }

    private async Task<JsonElement> DeshacerPase(Guid lectura)
    {
        long id;
        await using (var alcance = api.Services.CreateAsyncScope())
            id = await alcance.ServiceProvider.GetRequiredService<AppDbContext>().Movimientos.Where(m => m.IdLectura == lectura).Select(m => m.Id).SingleAsync();
        var r = await admin.PostAsync($"/api/stock/movimientos/{id}/deshacer", null);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await Cuerpo(r);
    }

    private async Task<bool> NuncaExhibido(string codigo) =>
        (await admin.GetFromJsonAsync<JsonElement>("/api/stock/nunca-exhibidos")).GetProperty("modelos").EnumerateArray().Any(m => m.GetProperty("codigo").GetString() == codigo);

    [Fact]
    public async Task Deshacer_un_pase_al_local_quita_la_marca_que_puso_y_no_cuenta_como_exhibido()
    {
        if (!datos.Disponible) return;
        await MoverBien(admin, "PELOTAS", 3, null, "P01-E01-N01");
        var lectura = Guid.NewGuid();
        await PasarAlLocal(admin, "PELOTAS", "P01-E01-N01", 2, lectura);
        Assert.False(await NuncaExhibido("PEL-3"));
        var r = await DeshacerPase(lectura);
        Assert.True(r.GetProperty("paseAlLocal").GetProperty("quitada").GetBoolean());
        Assert.Equal(3m, await Saldo("P01-E01-N01", "PELOTAS"));
        var a = await EnLaBase("PELOTAS");
        Assert.Equal((false, (DateTimeOffset?)null, (DateTimeOffset?)null, (DateTimeOffset?)null), (a.EnLocal, a.EnLocalDesde, a.PrimeraVezLocal, a.UltimaVezLocal));
        // Vuelve al listado de los que nunca se exhibieron.
        Assert.True(await NuncaExhibido("PEL-3"));
        // Un movimiento común se deshace como siempre, sin nada del local.
        var comun = await MoverBien(admin, "PELOTAS", 1, null, "P01-E01-N01");
        var otro = await Cuerpo(await admin.PostAsync($"/api/stock/movimientos/{comun}/deshacer", null));
        Assert.False(otro.TryGetProperty("paseAlLocal", out _));
    }

    [Fact]
    public async Task Deshacer_un_pase_de_algo_ya_marcado_deja_la_marca_y_las_fechas_de_antes()
    {
        if (!datos.Disponible) return;
        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["PELOTAS"] }, enLocal = true });
        var antes = await EnLaBase("PELOTAS");
        await MoverBien(admin, "PELOTAS", 3, null, "P01-E01-N01");
        var lectura = Guid.NewGuid();
        await PasarAlLocal(admin, "PELOTAS", "P01-E01-N01", 1, lectura);
        var r = await DeshacerPase(lectura);
        Assert.False(r.GetProperty("paseAlLocal").GetProperty("quitada").GetBoolean());
        var a = await EnLaBase("PELOTAS");
        Assert.Equal((true, antes.PrimeraVezLocal, antes.UltimaVezLocal), (a.EnLocal, a.PrimeraVezLocal, a.UltimaVezLocal));
        Assert.False(await NuncaExhibido("PEL-3"));
    }

    [Fact]
    public async Task Deshacer_un_pase_con_una_marca_posterior_deja_la_marca_y_cuenta_solo_la_posterior()
    {
        if (!datos.Disponible) return;
        await MoverBien(admin, "PELOTAS", 3, null, "P01-E01-N01");
        var lectura = Guid.NewGuid();
        await PasarAlLocal(admin, "PELOTAS", "P01-E01-N01", 1, lectura);
        // Después alguien le quita la marca y la vuelve a poner.
        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["PELOTAS"] }, enLocal = false });
        await admin.PutAsJsonAsync("/api/stock/articulos/local", new { ids = new[] { articulos["PELOTAS"] }, enLocal = true });
        DateTimeOffset posterior;
        await using (var alcance = api.Services.CreateAsyncScope())
            posterior = await alcance.ServiceProvider.GetRequiredService<AppDbContext>().RegistrosAuditoria
                .Where(x => x.EntidadId == articulos["PELOTAS"].ToString() && x.Accion == "Cambio" && x.DetalleJson.Contains("\"ahora\":true")).Select(x => x.FechaHora).SingleAsync();
        var r = await DeshacerPase(lectura);
        Assert.False(r.GetProperty("paseAlLocal").GetProperty("quitada").GetBoolean());
        var a = await EnLaBase("PELOTAS");
        Assert.True(a.EnLocal);
        Assert.Equal(posterior.ToUnixTimeMilliseconds(), a.PrimeraVezLocal!.Value.ToUnixTimeMilliseconds());
        Assert.Equal(posterior.ToUnixTimeMilliseconds(), a.UltimaVezLocal!.Value.ToUnixTimeMilliseconds());
        Assert.False(await NuncaExhibido("PEL-3"));
    }

    [Fact]
    public async Task Lo_completado_desde_la_auditoria_no_cuenta_los_pases_deshechos()
    {
        if (!datos.Disponible) return;
        await MoverBien(admin, "PELOTAS", 3, null, "P01-E01-N01");
        var deshecho = Guid.NewGuid();
        await PasarAlLocal(admin, "PELOTAS", "P01-E01-N01", 1, deshecho);
        await DeshacerPase(deshecho);
        await MoverBien(admin, "ULTRA102", 3, null, "P01-E01-N01");
        await PasarAlLocal(admin, "ULTRA102", "P01-E01-N01", 1, Guid.NewGuid());
        // Como antes de la migración: sin las fechas.
        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Articulos.ExecuteUpdateAsync(s => s.SetProperty(a => a.PrimeraVezLocal, (DateTimeOffset?)null).SetProperty(a => a.UltimaVezLocal, (DateTimeOffset?)null));
        await db.Database.ExecuteSqlRawAsync(Api.Features.Stock.NuncaExhibidos.SqlCompletar);
        Assert.Null((await EnLaBase("PELOTAS")).PrimeraVezLocal);
        Assert.NotNull((await EnLaBase("ULTRA102")).PrimeraVezLocal);
        Assert.True(await NuncaExhibido("PEL-3"));
        Assert.False(await NuncaExhibido("ULTRA102"));
    }

    private async Task<DateTimeOffset> CuandoLectura(Guid lectura)
    {
        await using var alcance = api.Services.CreateAsyncScope();
        var texto = lectura.ToString();
        return await alcance.ServiceProvider.GetRequiredService<AppDbContext>().RegistrosAuditoria
            .Where(x => (x.Accion == "Pasó al local" || x.Accion == "Guardado en el local") && x.DetalleJson.Contains(texto)).Select(x => x.FechaHora).SingleAsync();
    }

    private static void MismaFecha(DateTimeOffset esperada, DateTimeOffset? real) =>
        Assert.Equal(esperada.ToUnixTimeMilliseconds(), real!.Value.ToUnixTimeMilliseconds());

    [Theory]
    [InlineData("pase", true)]
    [InlineData("pase", false)]
    [InlineData("guardado", true)]
    [InlineData("guardado", false)]
    public async Task Deshacer_un_pase_con_otra_entrada_posterior_rearma_las_fechas_con_lo_vigente_y_deshacer_las_dos_lo_deja_sin_exhibir(string segunda, bool primeroElPase)
    {
        if (!datos.Disponible) return;
        await MoverBien(admin, "PELOTAS", 3, null, "P01-E01-N01");
        // Pase 1 sobre un producto que nunca estuvo en el local; después otra entrada (otro pase o «Guardar en el LOCAL») con la marca ya puesta.
        var pase = Guid.NewGuid();
        await PasarAlLocal(admin, "PELOTAS", "P01-E01-N01", 1, pase);
        var otra = Guid.NewGuid();
        if (segunda == "pase") await PasarAlLocal(admin, "PELOTAS", "P01-E01-N01", 1, otra);
        else Assert.True((await admin.PostAsJsonAsync("/api/stock/local/marcar", new { articuloId = articulos["PELOTAS"], idLectura = otra })).IsSuccessStatusCode);
        var (t1, t2) = (await CuandoLectura(pase), await CuandoLectura(otra));

        async Task Deshacer(Guid lectura)
        {
            if (lectura == pase || segunda == "pase") { await DeshacerPase(lectura); return; }
            var r = await admin.PostAsJsonAsync("/api/stock/local/deshacer", new { idLectura = lectura });
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        }

        // Se deshace una: la marca queda y las fechas son las de la que sigue vigente, no las copiadas de antes.
        await Deshacer(primeroElPase ? pase : otra);
        var vigente = primeroElPase ? t2 : t1;
        var a = await EnLaBase("PELOTAS");
        Assert.True(a.EnLocal);
        MismaFecha(vigente, a.PrimeraVezLocal);
        MismaFecha(vigente, a.UltimaVezLocal);
        Assert.False(await NuncaExhibido("PEL-3"));

        // Lo completado desde la auditoría (la migración) da lo mismo.
        await using (var alcance = api.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Articulos.ExecuteUpdateAsync(s => s.SetProperty(x => x.PrimeraVezLocal, (DateTimeOffset?)null).SetProperty(x => x.UltimaVezLocal, (DateTimeOffset?)null));
            await db.Database.ExecuteSqlRawAsync(Api.Features.Stock.NuncaExhibidos.SqlCompletar);
        }
        a = await EnLaBase("PELOTAS");
        MismaFecha(vigente, a.PrimeraVezLocal);
        MismaFecha(vigente, a.UltimaVezLocal);

        // Se deshacen las dos: sin marca, sin fechas y nunca exhibido.
        await Deshacer(primeroElPase ? otra : pase);
        a = await EnLaBase("PELOTAS");
        Assert.False(a.EnLocal);
        Assert.Null(a.PrimeraVezLocal);
        Assert.Null(a.UltimaVezLocal);
        Assert.True(await NuncaExhibido("PEL-3"));
    }
}
