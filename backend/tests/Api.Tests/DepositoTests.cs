using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Api.Features.Deposito;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

public sealed class CodigosUbicacionTests
{
    [Fact]
    public void Solape_historico_admite_mejoras_y_rechaza_agravamiento()
    {
        var a = new Estanteria { Id = Guid.NewGuid(), X = 2, Y = 2, Ancho = 2, Profundidad = 1 };
        var b = new Estanteria { Id = Guid.NewGuid(), X = 3.5, Y = 2, Ancho = 2, Profundidad = 1 };
        DatosEstanteria Pieza(Guid id, double x) => new(id, 1, 1, x, 2, 0, 2, 1, 2, 1, 1, null);
        string? Error(double x) => ColisionesMuebles.Error([Pieza(a.Id, x), Pieza(b.Id, b.X)], [a, b]);
        Assert.Null(Error(1.8));
        Assert.Null(Error(1.5));
        Assert.NotNull(Error(2.1));
    }

    [Fact]
    public void El_codigo_lleva_pasillo_estanteria_y_nivel_y_la_posicion_solo_si_hay_mas_de_una()
    {
        Assert.Equal("P02-E03-N02", CodigosUbicacion.DeEstante(2, 3, 2, 1, posicionesPorNivel: 1));
        Assert.Equal("P02-E03-N02-C01", CodigosUbicacion.DeEstante(2, 3, 2, 1, posicionesPorNivel: 2));
        Assert.Equal("P12-E40-N10-C15", CodigosUbicacion.DeEstante(12, 40, 10, 15, posicionesPorNivel: 20));
    }

    [Fact]
    public void Las_ubicaciones_se_generan_desde_el_nivel_1_que_es_el_de_abajo()
    {
        var e = new Estanteria { Pasillo = 1, Numero = 2, Niveles = 3, PosicionesPorNivel = 2 };
        var codigos = CodigosUbicacion.DeEstanteria(e).ToList();
        Assert.Equal(6, codigos.Count);
        Assert.Equal(["P01-E02-N01-C01", "P01-E02-N01-C02", "P01-E02-N02-C01"], codigos.Take(3).Select(c => c.Codigo));
        Assert.All(codigos, c => Assert.Equal(e.Id, c.EstanteriaId));
        Assert.Equal(1, codigos[0].Nivel);
    }

    [Theory]
    [InlineData("RECEPCION", true)]
    [InlineData("CUARENTENA-2", true)]
    [InlineData("rec", false)]
    [InlineData("X", false)]
    [InlineData("P01-E02", false)]
    [InlineData("CON ESPACIO", false)]
    public void El_codigo_de_zona_no_se_confunde_con_uno_de_estanteria(string codigo, bool valido) =>
        Assert.Equal(valido, CodigosUbicacion.ErrorCodigoZona(codigo) is null);
}

public sealed class FormatoImagenTests
{
    /// <summary>Cabecera de un PNG con sus medidas: alcanza para reconocerlo.</summary>
    internal static byte[] Png(int ancho, int alto)
    {
        var d = new byte[64];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(d, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(16), (uint)ancho);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(20), (uint)alto);
        return d;
    }

    /// <summary>
    /// Un JPG de 900 × 600 con un bloque EXIF que dice cómo mostrarlo (6 = girar 90°, como una foto vertical de celular).
    /// En orden Intel o Motorola: los celulares usan los dos.
    /// </summary>
    internal static byte[] Jpg(int? orientacion, bool intel = true)
    {
        var d = new List<byte> { 0xFF, 0xD8 };
        if (orientacion is { } o)
        {
            byte[] tiff = intel
                ? [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, (byte)o, 0, 0, 0, 0, 0, 0, 0]
                : [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)o, 0, 0, 0, 0, 0, 0];
            var app1 = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
            d.AddRange([0xFF, 0xE1, (byte)((app1.Length + 2) >> 8), (byte)((app1.Length + 2) & 0xFF)]);
            d.AddRange(app1);
        }
        d.AddRange([0xFF, 0xC0, 0x00, 0x11, 0x08, 0x02, 0x58, 0x03, 0x84, 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        return [.. d];
    }

    [Fact]
    public void Lee_la_orientacion_EXIF_de_un_JPG()
    {
        Assert.Equal(6, FormatoImagen.Detectar(Jpg(6))?.Orientacion);
        Assert.Equal(6, FormatoImagen.Detectar(Jpg(6, intel: false))?.Orientacion);
        Assert.Equal(1, FormatoImagen.Detectar(Jpg(1))?.Orientacion);
        var sinExif = FormatoImagen.Detectar(Jpg(null));
        Assert.Equal((900, 600, (int?)null), (sinExif!.AnchoPx, sinExif.AltoPx, sinExif.Orientacion));
    }

    [Fact]
    public void Reconoce_PNG_JPG_y_WebP_por_el_contenido_y_lee_las_medidas()
    {
        Assert.Equal(new ImagenDetectada("image/png", 1200, 800), FormatoImagen.Detectar(Png(1200, 800)));

        // JPEG: inicio, un APP0 y el cuadro (SOF0) con alto 600 y ancho 900.
        byte[] jpg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00, 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x02, 0x58, 0x03, 0x84, 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal(new ImagenDetectada("image/jpeg", 900, 600), FormatoImagen.Detectar(jpg));

        var webp = new byte[30];
        "RIFF"u8.CopyTo(webp); "WEBP"u8.CopyTo(webp.AsSpan(8)); "VP8X"u8.CopyTo(webp.AsSpan(12));
        (webp[24], webp[25], webp[27], webp[28]) = (0x1F, 0x03, 0xC7, 0x01); // 799 + 1 y 455 + 1
        Assert.Equal(new ImagenDetectada("image/webp", 800, 456), FormatoImagen.Detectar(webp));
    }

    [Fact]
    public void Rechaza_SVG_texto_y_medidas_imposibles()
    {
        Assert.Null(FormatoImagen.Detectar("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8));
        Assert.Null(FormatoImagen.Detectar("esto no es una imagen, aunque se llame croquis.png"u8));
        Assert.Null(FormatoImagen.Detectar(Png(0, 800)));
        Assert.Null(FormatoImagen.Detectar(Png(50_000, 800)));
        Assert.Null(FormatoImagen.Detectar([]));
    }
}

public sealed class ContornoTests
{
    /// <summary>El depósito de Empire: entrantes por la escalera (lado derecho, arriba) y por el patio (lado izquierdo).</summary>
    internal static readonly Punto[] Empire =
    [
        new(0, 0), new(6.90, 0), new(6.90, 2.00), new(5.95, 2.25), new(5.95, 5.95), new(6.90, 5.95), new(6.90, 17.05),
        new(8.70, 17.05), new(8.70, 20.10), new(0, 20.10), new(0, 6.10), new(5.00, 6.10), new(5.00, 3.55), new(0, 3.55),
    ];

    [Fact]
    public void Un_contorno_concavo_como_el_de_Empire_es_valido()
    {
        Assert.Null(Contorno.Error(Empire, 500));
        Assert.True(Math.Abs(Contorno.Area(Empire)) > 100);
    }

    [Fact]
    public void Rechaza_lados_que_se_cruzan()
    {
        // Un moño: el lado 1 (0,0 → 4,4) y el 3 (4,0 → 0,4) se cruzan en el medio.
        Punto[] monio = [new(0, 0), new(4, 4), new(4, 0), new(0, 4)];
        Assert.Equal((0, 2), Contorno.LadosQueSeCruzan(monio));
        Assert.Contains("se cruzan", Contorno.Error(monio, 500));
        // Un lado que vuelve sobre el anterior.
        Assert.NotNull(Contorno.LadosQueSeCruzan([new(0, 0), new(4, 0), new(2, 0), new(2, 3)]));
        // Un punto que toca un lado que no es vecino.
        Assert.NotNull(Contorno.LadosQueSeCruzan([new(0, 0), new(4, 0), new(4, 4), new(2, 0), new(0, 4)]));
    }

    [Theory]
    [InlineData("0;0|4;0", "de 3 a 100")]
    [InlineData("0;0|4;0|4;4|4;4", "son el mismo")]
    [InlineData("0;0|4;0|4;4|0;0", "son el mismo")]
    [InlineData("0;0|4;0|8;0", "se cruzan")]
    [InlineData("0;0|0,05;0|0;0,05", "superficie")]
    [InlineData("-1;0|4;0|4;4", "entre 0 y")]
    [InlineData("0;0|600;0|4;4", "entre 0 y")]
    public void Rechaza_contornos_imposibles(string puntos, string mensaje)
    {
        var lista = puntos.Split('|').Select(p => p.Split(';')).Select(p => new Punto(double.Parse(p[0].Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture), double.Parse(p[1].Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture))).ToList();
        Assert.Contains(mensaje, Contorno.Error(lista, 500));
    }

    [Fact]
    public void Acepta_hasta_100_puntos()
    {
        var circulo = Enumerable.Range(0, 100).Select(i => new Punto(50 + 40 * Math.Cos(i * Math.PI / 50), 50 + 40 * Math.Sin(i * Math.PI / 50))).ToList();
        Assert.Null(Contorno.Error(Contorno.Redondear(circulo), 500));
        circulo.Add(new Punto(90, 49));
        Assert.Contains("de 3 a 100", Contorno.Error(circulo, 500));
    }

    [Fact]
    public void Se_guarda_compacto_y_se_lee_igual()
    {
        var texto = Contorno.AGuardar(Contorno.Redondear([new(0, 0), new(6.9000001, 0), new(6.9, 2.25)]));
        Assert.Equal("[[0,0],[6.9,0],[6.9,2.25]]", texto);
        Assert.Equal([new(0, 0), new(6.9, 0), new(6.9, 2.25)], Contorno.Leer(texto));
        Assert.Null(Contorno.Leer(null));
    }
}

public sealed class DepositoTests(BasePrueba datos) : IClassFixture<BasePrueba>
{
    private const string Provisoria = "Provisoria-123";
    private static readonly Guid SectorTenis = Guid.Parse("00000000-0000-0000-0000-00000000a001");

    private static async Task<HttpClient> Persona(ApiPrueba api, HttpClient admin, string usuario, string perfil)
    {
        var r = await admin.PostAsJsonAsync("/api/usuarios", new { nombre = usuario, nombreUsuario = usuario, password = Provisoria, perfil, activo = true, ajustes = new { } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return await api.Sesion(usuario, Provisoria);
    }

    [Fact]
    public async Task Perimetro_rechaza_invasiones_sin_modificar_la_version()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var version = await Version(admin);
        var id = Guid.NewGuid();
        object En(double x, double giro) => new
        {
            version,
            confirmarReimpresion = true,
            plano = new
            {
                nombre = "Planta",
                ancho = 10,
                largo = 10,
                alto = 4,
                croquisEscala = 0.02,
                croquisOpacidad = 0.5,
                exclusiones = new[] { new Punto[] { new(4, 2), new(4.2, 2), new(4.2, 2.2), new(4, 2.2) } },
            },
            estanterias = new[] { new { id, pasillo = 1, numero = 1, x, y = 2, rotacion = giro, ancho = 3, profundidad = 1, alto = 2, niveles = 1, posicionesPorNivel = 1 } },
        };
        version = await GuardarBien(admin, En(0.5, 90));
        foreach (var intento in new[] { En(0.5, 0), En(3, 0), En(10, 45) })
            Assert.Equal(HttpStatusCode.BadRequest, (await Guardar(admin, intento)).StatusCode);
        Assert.Equal(version, await Version(admin));
        var plano = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("plano");
        Assert.Equal(4, plano.GetProperty("exclusiones")[0].GetArrayLength());
    }

    [Fact]
    public async Task Contacto_admitido_pero_la_api_rechaza_ampliar_sobre_otro_mueble()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var id = Guid.NewGuid();
        var otro = Estanteria(Guid.NewGuid(), 1, 2, x: 4);
        object Pieza(double ancho) => new
        {
            id,
            pasillo = 1,
            numero = 1,
            x = 2,
            y = 2,
            rotacion = 0,
            ancho,
            profundidad = 1,
            alto = 2,
            niveles = 2,
            posicionesPorNivel = 1,
        };
        var v = await GuardarBien(admin, Pedido(await Version(admin), [Pieza(2.5), otro], confirmar: true));
        var r = await Guardar(admin, Pedido(v, [Pieza(2.501), otro], confirmar: true));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("superponen", await r.Content.ReadAsStringAsync());
        Assert.Equal(v, await Version(admin));
    }

    private static object Estanteria(Guid id, int pasillo, int numero, int niveles = 3, int posiciones = 1, double x = 2) =>
        new { id, pasillo, numero, x, y = 2, rotacion = 0, ancho = 1.5, profundidad = 0.5, alto = 2, niveles, posicionesPorNivel = posiciones, sectorId = SectorTenis };

    private static object Pedido(int version, IEnumerable<object>? estanterias = null, IEnumerable<object>? zonas = null, bool confirmar = false) => new
    {
        version,
        confirmarReimpresion = confirmar,
        plano = new { nombre = "Depósito", ancho = 20, largo = 12, alto = 4, croquisEscala = 0.02, croquisX = 0, croquisY = 0, croquisOpacidad = 0.5 },
        sectores = new[] { new { id = SectorTenis, nombre = "Tenis", color = "#2e7d32", x = 5, y = 5, ancho = 6, largo = 4, rotacion = 0 } },
        estanterias = estanterias ?? [],
        zonas = zonas ?? [],
    };

    private static async Task<int> Version(HttpClient c) => (await c.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("version").GetInt32();

    private static async Task<HttpResponseMessage> Guardar(HttpClient c, object pedido) => await c.PutAsJsonAsync("/api/deposito", pedido);

    private static async Task<int> GuardarBien(HttpClient c, object pedido)
    {
        var r = await Guardar(c, pedido);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();
    }

    /// <summary>Las activas, de la API: código e Id.</summary>
    private static async Task<Dictionary<string, Guid>> Activas(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement[]>("/api/deposito/ubicaciones"))!.ToDictionary(u => u.GetProperty("codigo").GetString()!, u => u.GetProperty("id").GetGuid());

    private static async Task<List<Ubicacion>> TodasEnLaBase(ApiPrueba api, Guid estanteria, Guid zona)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Ubicaciones.AsNoTracking().Where(u => u.EstanteriaId == estanteria || u.ZonaId == zona).ToListAsync();
    }

    [Fact]
    public async Task Cada_perfil_ve_o_edita_segun_sus_permisos()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/deposito")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/deposito/croquis")).StatusCode);

        var admin = await api.Sesion("admin");
        var encargado = await Persona(api, admin, "encargado-dep", "encargado");
        var recepcion = await Persona(api, admin, "recepcion-dep", "recepcion");
        var armador = await Persona(api, admin, "armador-dep", "armador");
        var consulta = await Persona(api, admin, "consulta-dep", "consulta");

        foreach (var c in new[] { encargado, recepcion, armador, consulta })
        {
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/deposito")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/deposito/ubicaciones")).StatusCode);
        }
        foreach (var c in new[] { recepcion, armador, consulta })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Guardar(c, Pedido(0))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsync("/api/deposito/croquis?version=0", new ByteArrayContent(FormatoImagenTests.Png(10, 10)))).StatusCode);
        }
        var leida = await Version(encargado);
        await GuardarBien(encargado, Pedido(leida, confirmar: true));
        Assert.Equal(leida + 1, await Version(consulta));
    }

    [Fact]
    public async Task Las_ubicaciones_se_generan_conservan_su_Id_y_nunca_se_borran()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var id = Guid.NewGuid();
        var zona = Guid.NewGuid();
        var cuarentena = new { id = zona, tipo = "Cuarentena", nombre = "Cuarentena", codigo = "CUARENTENA", x = 18, y = 10, ancho = 2, largo = 2, rotacion = 0 };

        var v = await GuardarBien(admin, Pedido(await Version(admin), [Estanteria(id, 1, 1, niveles: 3)], [cuarentena], confirmar: true));
        var primeras = await Activas(admin);
        // El sector del plano tiene también su ubicación (SEC-TENIS).
        Assert.Equal(["CUARENTENA", "P01-E01-N01", "P01-E01-N02", "P01-E01-N03", "SEC-TENIS"], primeras.Keys.Order(StringComparer.Ordinal));

        // Cambia el pasillo: mismas ubicaciones, otro código.
        v = await GuardarBien(admin, Pedido(v, [Estanteria(id, 2, 1, niveles: 3)], [cuarentena], confirmar: true));
        var movidas = await Activas(admin);
        Assert.Equal(primeras["P01-E01-N02"], movidas["P02-E01-N02"]);
        Assert.Equal(primeras["CUARENTENA"], movidas["CUARENTENA"]);

        // Dos posiciones por nivel: las que había son la C01 y se agregan las C02.
        v = await GuardarBien(admin, Pedido(v, [Estanteria(id, 2, 1, niveles: 3, posiciones: 2)], [cuarentena], confirmar: true));
        var conPosiciones = await Activas(admin);
        Assert.Equal(8, conPosiciones.Count);
        Assert.Equal(primeras["P01-E01-N03"], conPosiciones["P02-E01-N03-C01"]);

        // Menos niveles: el de arriba queda inactivo, no se borra.
        v = await GuardarBien(admin, Pedido(v, [Estanteria(id, 2, 1, niveles: 2, posiciones: 2)], [cuarentena], confirmar: true));
        Assert.Equal(6, (await Activas(admin)).Count);
        Assert.Equal(7, (await TodasEnLaBase(api, id, zona)).Count);

        // Sin la estantería ni la zona: todo inactivo y todo sigue en la base.
        v = await GuardarBien(admin, Pedido(v, confirmar: true));
        Assert.Equal(["SEC-TENIS"], (await Activas(admin)).Keys);
        var todas = await TodasEnLaBase(api, id, zona);
        Assert.Equal(7, todas.Count);
        Assert.All(todas, u => Assert.False(u.Activa));

        // Vuelve: las mismas ubicaciones, reactivadas.
        await GuardarBien(admin, Pedido(v, [Estanteria(id, 1, 1, niveles: 3)], [cuarentena], confirmar: true));
        var otraVez = await Activas(admin);
        Assert.Equal(primeras["P01-E01-N01"], otraVez["P01-E01-N01"]);
        Assert.Equal(primeras["CUARENTENA"], otraVez["CUARENTENA"]);
    }

    [Fact]
    public async Task Los_codigos_repetidos_se_rechazan_y_dos_estanterias_pueden_intercambiar_el_numero()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var v = await Version(admin);

        var repetida = await Guardar(admin, Pedido(v, [Estanteria(a, 1, 1), Estanteria(b, 1, 1, x: 5)]));
        Assert.Equal(HttpStatusCode.BadRequest, repetida.StatusCode);
        Assert.Contains("P01-E01", await repetida.Content.ReadAsStringAsync());
        var zonasRepetidas = new[] { "Recepcion", "Embalaje" }.Select(t => new { id = Guid.NewGuid(), tipo = t, nombre = t, codigo = "MESA", x = 1, y = 1, ancho = 1, largo = 1, rotacion = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, (await Guardar(admin, Pedido(v, zonas: zonasRepetidas))).StatusCode);
        Assert.Equal(v, await Version(admin));

        v = await GuardarBien(admin, Pedido(v, [Estanteria(a, 1, 1), Estanteria(b, 1, 2, x: 5)], confirmar: true));
        var antes = await Activas(admin);
        await GuardarBien(admin, Pedido(v, [Estanteria(a, 1, 2), Estanteria(b, 1, 1, x: 5)], confirmar: true));
        var despues = await Activas(admin);
        Assert.Equal(antes["P01-E01-N01"], despues["P01-E02-N01"]);
        Assert.Equal(antes["P01-E02-N01"], despues["P01-E01-N01"]);
    }

    [Fact]
    public async Task Si_otra_persona_guardo_antes_da_409_y_no_se_pisa_nada()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var otro = await Persona(api, admin, "encargado-version", "encargado");
        var leida = await Version(admin);

        await GuardarBien(otro, Pedido(leida, [Estanteria(Guid.NewGuid(), 5, 1)], confirmar: true));
        var tarde = await Guardar(admin, Pedido(leida, [Estanteria(Guid.NewGuid(), 6, 1)]));
        Assert.Equal(HttpStatusCode.Conflict, tarde.StatusCode);
        Assert.Equal("version", (await tarde.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("motivo").GetString());

        var codigos = (await Activas(admin)).Keys.ToList();
        Assert.Contains("P05-E01-N01", codigos);
        Assert.DoesNotContain("P06-E01-N01", codigos);
        Assert.Equal(leida + 1, await Version(admin));
    }

    [Fact]
    public async Task El_contorno_se_valida_define_ancho_y_largo_va_a_la_auditoria_y_un_plano_viejo_sigue_siendo_un_rectangulo()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        object ConContorno(int version, object? contorno) => new
        {
            version,
            confirmarReimpresion = true,
            // El ancho y el largo que manda no cuentan: salen del contorno.
            plano = new { nombre = "Depósito", ancho = 1, largo = 1, alto = 4, croquisEscala = 0.02, croquisX = 0, croquisY = 0, croquisOpacidad = 0.5, contorno },
            sectores = Array.Empty<object>(),
            estanterias = Array.Empty<object>(),
            zonas = Array.Empty<object>(),
        };

        var cruzado = await Guardar(admin, ConContorno(await Version(admin), new[] { new { x = 0, y = 0 }, new { x = 4, y = 4 }, new { x = 4, y = 0 }, new { x = 0, y = 4 } }));
        Assert.Equal(HttpStatusCode.BadRequest, cruzado.StatusCode);
        Assert.Contains("se cruzan", await cruzado.Content.ReadAsStringAsync());

        var version = await GuardarBien(admin, ConContorno(await Version(admin), ContornoTests.Empire.Select(p => new { x = p.X, y = p.Y })));
        var leido = await admin.GetFromJsonAsync<JsonElement>("/api/deposito");
        var plano = leido.GetProperty("plano");
        Assert.Equal((8.7, 20.1), (plano.GetProperty("ancho").GetDouble(), plano.GetProperty("largo").GetDouble()));
        Assert.Equal(14, plano.GetProperty("contorno").GetArrayLength());
        Assert.Equal(5.95, plano.GetProperty("contorno")[3].GetProperty("x").GetDouble());

        // Con una versión vieja no se pisa el contorno.
        var tarde = await Guardar(admin, ConContorno(version - 1, new[] { new { x = 0, y = 0 }, new { x = 3, y = 0 }, new { x = 3, y = 3 } }));
        Assert.Equal(HttpStatusCode.Conflict, tarde.StatusCode);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var registro = await db.RegistrosAuditoria.AsNoTracking().Where(r => r.Entidad == "Plano").OrderByDescending(r => r.Id).FirstAsync();
            Assert.Contains("\"Contorno\"", registro.DetalleJson);
            Assert.Contains("[8.7,17.05]", registro.DetalleJson);
        }

        // Un cliente viejo, que no conoce el contorno: vuelve a ser el rectángulo que manda.
        await GuardarBien(admin, Pedido(version, confirmar: true));
        plano = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("plano");
        Assert.Equal(JsonValueKind.Null, plano.GetProperty("contorno").ValueKind);
        Assert.Equal((20.0, 12.0), (plano.GetProperty("ancho").GetDouble(), plano.GetProperty("largo").GetDouble()));
    }

    private static async Task<JsonElement[]> Etiquetas(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/deposito/etiquetas")).GetProperty("etiquetas").EnumerateArray().ToArray();

    [Fact]
    public async Task Las_etiquetas_las_imprimen_encargado_y_recepcion_y_se_marcan_solo_si_el_codigo_sigue_igual()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var recepcion = await Persona(api, admin, "recepcion-etq", "recepcion");
        var armador = await Persona(api, admin, "armador-etq", "armador");

        // Permiso deposito.etiquetas: Recepción sí, Armador no (aunque ve el plano).
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.GetAsync("/api/deposito/etiquetas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await armador.PostAsJsonAsync("/api/deposito/etiquetas/impresas", new { etiquetas = new[] { new { id = Guid.NewGuid(), codigo = "X" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await armador.GetAsync("/api/deposito")).StatusCode);

        var estanteria = Guid.NewGuid();
        var version = await GuardarBien(admin, Pedido(await Version(admin), [Estanteria(estanteria, 7, 1, niveles: 2)], confirmar: true));
        var impresas = (await Etiquetas(recepcion)).Where(e => e.GetProperty("codigo").GetString()!.StartsWith("P07-E01")).ToList();
        Assert.Equal(2, impresas.Count);
        Assert.All(impresas, e => Assert.False(e.GetProperty("impresa").GetBoolean()));
        Assert.Equal("Tenis", impresas[0].GetProperty("sector").GetString());
        Assert.Equal(7, impresas[0].GetProperty("pasillo").GetInt32());

        // Entre imprimir y confirmar, alguien cambia el pasillo: los códigos impresos ya no sirven y no se marcan.
        await GuardarBien(admin, Pedido(version, [Estanteria(estanteria, 8, 1, niveles: 2)], confirmar: true));
        var r = await recepcion.PostAsJsonAsync("/api/deposito/etiquetas/impresas",
            new { etiquetas = impresas.Select(e => new { id = e.GetProperty("id").GetGuid(), codigo = e.GetProperty("codigo").GetString() }) });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var resultado = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, resultado.GetProperty("marcadas").GetInt32());
        var noMarcadas = resultado.GetProperty("noMarcadas").EnumerateArray().ToList();
        Assert.Equal(["P07-E01-N01", "P07-E01-N02"], noMarcadas.Select(n => n.GetProperty("codigo").GetString()));
        Assert.Equal(["P08-E01-N01", "P08-E01-N02"], noMarcadas.Select(n => n.GetProperty("actual").GetString()));

        // Se reimprimen con el código nuevo y se confirma sólo la que salió bien, más una que no existe.
        var nuevas = (await Etiquetas(recepcion)).Where(e => e.GetProperty("codigo").GetString()!.StartsWith("P08-E01")).ToList();
        var buena = nuevas.Single(e => e.GetProperty("nivel").GetInt32() == 1);
        r = await recepcion.PostAsJsonAsync("/api/deposito/etiquetas/impresas", new
        {
            etiquetas = new[] { new { id = buena.GetProperty("id").GetGuid(), codigo = buena.GetProperty("codigo").GetString() }, new { id = Guid.NewGuid(), codigo = (string?)"P08-E01-N09" } },
        });
        resultado = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, resultado.GetProperty("marcadas").GetInt32());
        Assert.Equal(JsonValueKind.Null, resultado.GetProperty("noMarcadas")[0].GetProperty("actual").ValueKind);

        var ahora = (await Etiquetas(recepcion)).Where(e => e.GetProperty("codigo").GetString()!.StartsWith("P08-E01")).ToDictionary(e => e.GetProperty("codigo").GetString()!, e => e.GetProperty("impresa").GetBoolean());
        Assert.Equal(new Dictionary<string, bool> { ["P08-E01-N01"] = true, ["P08-E01-N02"] = false }, ahora);

        // Queda en la auditoría, con quién y qué códigos.
        await using var scope = api.Services.CreateAsyncScope();
        var registro = await scope.ServiceProvider.GetRequiredService<AppDbContext>().RegistrosAuditoria.AsNoTracking()
            .Where(x => x.Entidad == "Etiquetas").OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal("recepcion-etq", registro.Usuario);
        Assert.Contains("P08-E01-N01", registro.DetalleJson);

        Assert.Equal(HttpStatusCode.BadRequest, (await recepcion.PostAsJsonAsync("/api/deposito/etiquetas/impresas", new { etiquetas = Array.Empty<object>() })).StatusCode);
        // Se saca la estantería, para que las demás pruebas no se encuentren con una etiqueta pegada.
        await GuardarBien(admin, Pedido(await Version(admin), confirmar: true));
    }

    [Fact]
    public async Task Mobiliario_conserva_rack_historico_y_solo_genera_ubicaciones_de_almacenamiento()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var rack = Estanteria(Guid.NewGuid(), 1, 1);
        var v = await GuardarBien(admin, Pedido(await Version(admin), [rack], confirmar: true));
        var originales = await Activas(admin);
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        object Pieza(int i, object mueble, int niveles = 2, int posicionesPorNivel = 3) => new
        {
            id = ids[i],
            pasillo = 1,
            numero = i + 2,
            x = 5 + 2 * i,
            y = 2,
            ancho = 1.7,
            alto = 1.2,
            profundidad = 0.6,
            niveles,
            posicionesPorNivel,
            mueble
        };
        var modular = Pieza(0, new { tipo = "Modular" });
        var opciones = new { tipo = "Mesa", colorSuperficie = "#1745ac", estanteInferior = true };
        var estacion = Guid.NewGuid();
        var lector = new AccesorioMesa("Lector", "Superior", 0, -.15, .12, .1, .2, 30);
        object Mesa(params AccesorioMesa[] accesorios) => Pieza(1, new {
            opciones.tipo, opciones.colorSuperficie, opciones.estanteInferior, estacion,
            estanteSuperior = true, superficie = "Lisa", accesorios
        }, 0, 0);
        foreach (var invalida in new[] { Mesa(lector, lector), Mesa(lector with { Y = .1 }), Mesa(lector with { Alto = 0 }) })
            Assert.Equal(HttpStatusCode.BadRequest, (await Guardar(admin, Pedido(v, [rack, modular, invalida]))).StatusCode);
        var mesa = Mesa(lector);
        object Cajones(bool mostrar) => Pieza(2, new { tipo = "Cajones", mostrarCajones = mostrar });
        v = await GuardarBien(admin, Pedido(v, [rack, modular, mesa, Cajones(true)]));
        var actuales = await Activas(admin);
        Assert.Equal(originales.Count + 12, actuales.Count);
        foreach (var (codigo, id) in originales) Assert.Equal(id, actuales[codigo]);
        Assert.DoesNotContain(actuales.Keys, k => k.StartsWith("P01-E03"));
        var muebles = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("estanterias");
        Assert.Equal("Modular", muebles[1].GetProperty("mueble").GetProperty("tipo").GetString());
        Assert.Equal("#1745ac", muebles[2].GetProperty("mueble").GetProperty("colorSuperficie").GetString());
        Assert.True(muebles[2].GetProperty("mueble").GetProperty("estanteInferior").GetBoolean());
        Assert.Equal(estacion, muebles[2].GetProperty("mueble").GetProperty("estacion").GetGuid());
        Assert.Equal("Lector", muebles[2].GetProperty("mueble").GetProperty("accesorios")[0].GetProperty("tipo").GetString());
        v = await GuardarBien(admin, Pedido(v, [rack, modular, Cajones(false)]));
        var despues = await Activas(admin);
        foreach (var (codigo, id) in actuales) Assert.Equal(id, despues[codigo]);
        foreach (var invalida in new[] { Pieza(1, opciones), Pieza(0, opciones, 0, 0), Pieza(1, new { tipo = "Mesa", colorSuperficie = "azul", estanteInferior = false }, 0, 0) })
            Assert.Equal(HttpStatusCode.BadRequest, (await Guardar(admin, Pedido(v, [invalida]))).StatusCode);
        Assert.Equal(v, await Version(admin));
    }

    [Fact]
    public async Task Distribucion_independiente_conserva_medidas_ids_y_avisa_antes_de_reducir()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var id = Guid.NewGuid();
        object Rack(int niveles, int posiciones, double altura) => new
        {
            id,
            pasillo = 1,
            numero = 1,
            x = 5,
            y = 2,
            ancho = 8.5,
            alto = 2,
            profundidad = 1.2,
            niveles,
            posicionesPorNivel = posiciones,
            anchoUtilCm = 840,
            alturaUtilCm = 30,
            distribucion = new { largoEspacioM = 1.6, ajustes = new[] { new { nivel = 2, posicion = 3, anchoUtilCm = 0.001, alturaUtilCm = altura } } }
        };
        var v = await GuardarBien(admin, Pedido(await Version(admin), [Rack(4, 3, 20)], confirmar: true));
        var originales = await Activas(admin);
        v = await GuardarBien(admin, Pedido(v, [Rack(6, 5, 0.00001)]));
        var actuales = await Activas(admin);
        Assert.Equal(31, actuales.Count);
        foreach (var (codigo, clave) in originales) Assert.Equal(clave, actuales[codigo]);
        var rack = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("estanterias")[0];
        Assert.Equal(8.5, rack.GetProperty("ancho").GetDouble());
        Assert.Equal(2, rack.GetProperty("alto").GetDouble());
        Assert.Equal(1.2, rack.GetProperty("profundidad").GetDouble());
        Assert.Equal(0.00001, rack.GetProperty("distribucion").GetProperty("ajustes")[0].GetProperty("alturaUtilCm").GetDouble());
        Assert.Equal(HttpStatusCode.BadRequest, (await Guardar(admin, Pedido(v, [Rack(6, 5, 0)]))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Guardar(admin, Pedido(v, [Rack(4, 3, 20)]))).StatusCode);
        Assert.Equal(v, await Version(admin));
        Assert.Equal(31, (await Activas(admin)).Count);
    }

    [Fact]
    public async Task Antes_de_cambiar_codigos_ya_impresos_avisa_cuales_hay_que_reimprimir()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var id = Guid.NewGuid();
        var v = await GuardarBien(admin, Pedido(await Version(admin), [Estanteria(id, 7, 1, niveles: 2)], confirmar: true));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Ubicaciones.Where(u => u.Codigo.StartsWith("P07-E01")).ExecuteUpdateAsync(s => s.SetProperty(u => u.CodigoImpreso, u => u.Codigo));
        }

        // Pasa a un nivel y a otro número: N01 cambia de código y N02 deja de existir.
        var cambio = Pedido(v, [Estanteria(id, 7, 9, niveles: 1)]);
        var aviso = await Guardar(admin, cambio);
        Assert.Equal(HttpStatusCode.Conflict, aviso.StatusCode);
        var cuerpo = await aviso.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("reimprimir", cuerpo.GetProperty("motivo").GetString());
        var etiquetas = cuerpo.GetProperty("etiquetas").EnumerateArray().Select(e => (e.GetProperty("anterior").GetString(), e.GetProperty("nuevo").GetString())).ToList();
        Assert.Equal([("P07-E01-N01", "P07-E09-N01"), ("P07-E01-N02", null)], etiquetas);
        Assert.Equal(v, await Version(admin));

        await GuardarBien(admin, Pedido(v, [Estanteria(id, 7, 9, niveles: 1)], confirmar: true));
        var ubicaciones = await admin.GetFromJsonAsync<JsonElement[]>("/api/deposito/ubicaciones");
        var nueva = Assert.Single(ubicaciones!, u => u.GetProperty("codigo").GetString() == "P07-E09-N01");
        Assert.False(nueva.GetProperty("impresa").GetBoolean());
    }

    [Fact]
    public async Task El_croquis_acepta_solo_imagenes_reales_de_hasta_10_MB_y_no_va_a_la_auditoria()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        // Si nadie guardó todavía el plano, no hay dónde apoyar el croquis.
        if (await Version(admin) == 0)
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync("/api/deposito/croquis?version=0", new ByteArrayContent(FormatoImagenTests.Png(10, 10)))).StatusCode);
        await GuardarBien(admin, Pedido(await Version(admin), confirmar: true));

        async Task<HttpStatusCode> Subir(byte[] contenido, string tipo)
        {
            var cuerpo = new ByteArrayContent(contenido);
            cuerpo.Headers.ContentType = new MediaTypeHeaderValue(tipo);
            return (await admin.PutAsync($"/api/deposito/croquis?version={await Version(admin)}", cuerpo)).StatusCode;
        }
        Assert.Equal(HttpStatusCode.BadRequest, await Subir(FormatoImagenTests.Jpg(6), "image/jpeg"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/deposito/croquis", new ByteArrayContent(FormatoImagenTests.Jpg(1)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Subir(FormatoImagenTests.Jpg(1), "image/jpeg"));
        Assert.Equal(HttpStatusCode.BadRequest, await Subir("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), "image/svg+xml"));
        Assert.Equal(HttpStatusCode.BadRequest, await Subir(Encoding.UTF8.GetBytes("no soy una imagen"), "image/png"));
        Assert.Equal(HttpStatusCode.BadRequest, await Subir([], "image/png"));
        var grande = new byte[FormatoImagen.MaximoBytes + 1];
        FormatoImagenTests.Png(100, 100).CopyTo(grande, 0);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await Subir(grande, "image/png"));

        var png = FormatoImagenTests.Png(1000, 600);
        Assert.Equal(HttpStatusCode.OK, await Subir(png, "application/octet-stream"));
        var leido = await admin.GetAsync("/api/deposito/croquis");
        Assert.Equal(HttpStatusCode.OK, leido.StatusCode);
        Assert.Equal("image/png", leido.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", leido.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(png, await leido.Content.ReadAsByteArrayAsync());
        var plano = await admin.GetFromJsonAsync<JsonElement>("/api/deposito");
        Assert.Equal(1000, plano.GetProperty("croquis").GetProperty("anchoPx").GetInt32());
        // Entra entera en el plano de 20 × 12 m: 0,02 m por píxel.
        Assert.Equal(0.02, plano.GetProperty("plano").GetProperty("croquisEscala").GetDouble(), 6);

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var registro = await db.RegistrosAuditoria.Where(r => r.Entidad == nameof(Plano) && r.DetalleJson.Contains("CroquisHuella")).OrderByDescending(r => r.Id).FirstAsync();
        Assert.DoesNotContain("Datos", registro.DetalleJson);
        Assert.DoesNotContain(Convert.ToBase64String(png[..12]), registro.DetalleJson);

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/deposito/croquis?version={await Version(admin)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/deposito/croquis")).StatusCode);
    }

    [Fact]
    public async Task Cambiar_el_croquis_pide_la_version_y_la_sube_asi_nadie_pisa_la_escala_nueva()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var admin = await api.Sesion("admin");
        var otro = await Persona(api, admin, "encargado-croquis", "encargado");
        var v = await GuardarBien(admin, Pedido(await Version(admin), confirmar: true));

        // El otro abrió el plano en la versión v; el administrador sube un croquis.
        var subida = await admin.PutAsync($"/api/deposito/croquis?version={v}", new ByteArrayContent(FormatoImagenTests.Png(2000, 1000)));
        Assert.Equal(HttpStatusCode.OK, subida.StatusCode);
        var nueva = (await subida.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();
        Assert.Equal(v + 1, nueva);
        Assert.Equal(nueva, await Version(otro));

        // Guardar con la versión vieja ya no pisa la escala nueva.
        var tarde = await Guardar(otro, Pedido(v));
        Assert.Equal(HttpStatusCode.Conflict, tarde.StatusCode);
        Assert.Equal("version", (await tarde.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("motivo").GetString());
        var plano = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("plano");
        Assert.Equal(0.01, plano.GetProperty("croquisEscala").GetDouble(), 6);

        // Lo mismo al subir o quitar con una versión vieja: 409 y no cambia nada.
        Assert.Equal(HttpStatusCode.Conflict, (await otro.PutAsync($"/api/deposito/croquis?version={v}", new ByteArrayContent(FormatoImagenTests.Png(10, 10)))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await otro.DeleteAsync($"/api/deposito/croquis?version={v}")).StatusCode);
        Assert.Equal(2000, (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("croquis").GetProperty("anchoPx").GetInt32());

        var quitado = await admin.DeleteAsync($"/api/deposito/croquis?version={nueva}");
        Assert.Equal(nueva + 1, (await quitado.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32());
    }
}
