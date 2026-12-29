import { spawn, spawnSync, type ChildProcess } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { createWriteStream, existsSync, mkdirSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'
import AdmZip from 'adm-zip'
import pg from 'pg'
import { arrancarDuxFalso, TOKEN_DUX_FALSO } from './duxFalso'
import { BASE, DIR_ESTADO, PERFILES, PUERTO_API, PUERTO_DUX, PUERTO_WEB, sesionDe, type Perfil } from './entorno'
import { PLANO } from './plano'
import { APP_FALSA, arrancarTiendaNubeFalsa, enLaTienda, SECRETO_TN_FALSO, TOKENS_TN_FALSOS, URL_TN } from './tiendaNubeFalsa'

/**
 * Antes de las pruebas de pantalla: una base nueva en postgres-pruebas, la API compilada aparte (no choca con otra que
 * esté corriendo), Vite, un Dux falso y los datos que usan las pruebas. Devuelve lo que se hace al terminar: apagar todo,
 * borrar esa base y tapar en las trazas las contraseñas y las cookies de la corrida.
 */
const WEB = fileURLToPath(new URL('..', import.meta.url))
const API_PROYECTO = join(WEB, '..', 'backend', 'src', 'Api')

/** Npgsql («Host=…;Port=…») a lo que entiende pg. */
function conexion(texto: string, base?: string): pg.ClientConfig {
  const partes = Object.fromEntries(texto.split(';').filter(Boolean).map(p => { const [k, ...v] = p.split('='); return [k!.trim().toLowerCase(), v.join('=')] }))
  return { host: partes.host, port: Number(partes.port ?? 5432), user: partes.username, password: partes.password, database: base ?? partes.database }
}

async function sql(maestra: string, consulta: string) {
  const c = new pg.Client(conexion(maestra))
  await c.connect()
  try { await c.query(consulta) } finally { await c.end() }
}

/** Un PFX descartable para cifrar las claves, como el que se carga en Railway: la API corre fuera de Development. */
function certificado(): string {
  const openssl = ['openssl', 'C:/Program Files/Git/usr/bin/openssl.exe', 'C:/Program Files/Git/mingw64/bin/openssl.exe']
    .find(o => spawnSync(o, ['version']).status === 0)
  if (!openssl) throw new Error('Falta openssl para generar el certificado de las pruebas.')
  const env = { ...process.env, MSYS_NO_PATHCONV: '1', MSYS2_ARG_CONV_EXCL: '*' }
  const [clave, cert, pfx] = ['e2e.key', 'e2e.crt', 'e2e.pfx'].map(n => join(DIR_ESTADO, n))
  const correr = (args: string[]) => {
    const r = spawnSync(openssl, args, { env })
    if (r.status !== 0) throw new Error(`openssl falló: ${r.stderr}`)
  }
  correr(['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-keyout', clave!, '-out', cert!, '-days', '2', '-subj', '/CN=MoroRack e2e'])
  correr(['pkcs12', '-export', '-inkey', clave!, '-in', cert!, '-out', pfx!, '-passout', 'pass:'])
  return readFileSync(pfx!).toString('base64')
}

function lanzar(nombre: string, comando: string, args: string[], opciones: { cwd: string; env: NodeJS.ProcessEnv }): ChildProcess {
  const registro = createWriteStream(join(DIR_ESTADO, `${nombre}.log`))
  const proceso = spawn(comando, args, { ...opciones, stdio: ['ignore', 'pipe', 'pipe'] })
  proceso.stdout!.pipe(registro)
  proceso.stderr!.pipe(registro)
  return proceso
}

async function esperarQueResponda(url: string, proceso: ChildProcess, segundos = 120) {
  for (let i = 0; i < segundos * 4; i++) {
    if (proceso.exitCode !== null) throw new Error(`${url}: el proceso terminó (${proceso.exitCode}); ver e2e/.estado`)
    try { if ((await fetch(url)).ok) return } catch { /* todavía no */ }
    await new Promise(r => setTimeout(r, 250))
  }
  throw new Error(`${url} no respondió en ${segundos} s`)
}

/** Un cliente de la API con su cookie de sesión. */
class Cliente {
  cookie = ''
  async pedir(metodo: string, ruta: string, cuerpo?: unknown) {
    const r = await fetch(`${BASE}${ruta}`, {
      method: metodo, headers: { 'Content-Type': 'application/json', ...(this.cookie ? { Cookie: this.cookie } : {}) },
      body: cuerpo === undefined ? undefined : JSON.stringify(cuerpo),
    })
    const nueva = r.headers.getSetCookie().find(c => c.startsWith('mororack.sesion='))
    if (nueva) this.cookie = nueva.split(';')[0]!
    if (!r.ok) throw new Error(`${metodo} ${ruta}: ${r.status} ${await r.text()}`)
    return r.status === 204 ? null : r.json()
  }
  /** Entra con la provisoria y la cambia por la propia, como la primera vez. */
  async entrar(usuario: string, provisoria: string, propia: string) {
    await this.pedir('POST', '/api/sesion/entrar', { usuario, password: provisoria })
    await this.pedir('POST', '/api/sesion/password', { passwordActual: provisoria, passwordNueva: propia })
  }
  guardarSesion(archivo: string) {
    const [name, value] = this.cookie.split('=')
    writeFileSync(archivo, JSON.stringify({
      cookies: [{ name, value, domain: 'localhost', path: '/', expires: -1, httpOnly: true, secure: false, sameSite: 'Lax' }], origins: [],
    }))
  }
}

const nueva = () => `E2e-${randomBytes(12).toString('base64url')}`

export default async function preparar() {
  const maestra = process.env.TEST_SQL_CONNECTION
  if (!maestra) throw new Error('Falta TEST_SQL_CONNECTION (la de postgres-pruebas, como para dotnet test).')
  if (!/Port=(5435|5432)\b/.test(maestra) || /Database=(?!postgres)/i.test(maestra))
    throw new Error('TEST_SQL_CONNECTION tiene que apuntar a postgres-pruebas (puerto 5435, o 5432 en la CI), base postgres.')
  rmSync(DIR_ESTADO, { recursive: true, force: true })
  mkdirSync(DIR_ESTADO, { recursive: true })

  const base = `mororack_e2e_${randomBytes(6).toString('hex')}`
  await sql(maestra, `CREATE DATABASE "${base}"`)
  process.env.MORORACK_TANDA = randomBytes(16).toString('hex')
  await sql(maestra, `COMMENT ON DATABASE "${base}" IS 'e2e:${process.env.MORORACK_TANDA}'`)
  const conexionApi = maestra.replace(/Database=[^;]*/i, `Database=${base}`)
  // Sólo el nombre de la base de esta corrida (sin contraseña): algunas pruebas preparan ahí datos de una versión anterior.
  writeFileSync(join(DIR_ESTADO, 'base.txt'), base)

  const procesos: ChildProcess[] = []
  const dux = await arrancarDuxFalso(PUERTO_DUX)
  const tienda = await arrancarTiendaNubeFalsa()
  const salidaApi = join(DIR_ESTADO, 'api')
  const compilado = spawnSync('dotnet', ['build', API_PROYECTO, '-c', 'Release', '-o', salidaApi, '--nologo', '-v', 'q'], { stdio: 'inherit' })
  if (compilado.status !== 0) throw new Error('No compiló la API.')

  const secretos: Record<Perfil, string> = Object.fromEntries(PERFILES.map(p => [p, nueva()])) as Record<Perfil, string>
  const provisoria = nueva()
  procesos.push(lanzar('api', 'dotnet', [join(salidaApi, 'Api.dll')], {
    cwd: salidaApi,
    env: {
      ...process.env, ASPNETCORE_ENVIRONMENT: 'E2E', ASPNETCORE_URLS: `http://localhost:${PUERTO_API}`,
      ConnectionStrings__Default: conexionApi, Admin__PasswordInicial: provisoria, DataProtection__Certificado: certificado(),
      Dux__UrlBase: `http://localhost:${PUERTO_DUX}/WSERP/rest/services/`, Dux__RevisarCadaSegundos: '0',
      // Tienda Nube falsa; la lectura la disparan las pruebas («Revisar ahora»), no un reloj.
      TiendaNube__UrlApi: `${URL_TN}/2025-03/`, TiendaNube__UrlAutorizacion: `${URL_TN}/apps/`, TiendaNube__RevisarCadaSegundos: '0',
    },
  }))
  procesos.push(lanzar('web', process.execPath, [join(WEB, 'node_modules', 'vite', 'bin', 'vite.js'), '--port', String(PUERTO_WEB), '--strictPort'], {
    cwd: WEB, env: { ...process.env, MORORACK_API: `http://localhost:${PUERTO_API}` },
  }))

  const terminar = async () => {
    for (const p of procesos) p.kill()
    await new Promise<void>(r => dux.close(() => r()))
    await new Promise<void>(r => tienda.close(() => r()))
    await sql(maestra, `DROP DATABASE IF EXISTS "${base}" WITH (FORCE)`)
    taparSecretos(Object.values(secretos).concat(provisoria, SECRETO_TN_FALSO, ...TOKENS_TN_FALSOS))
    // Contraseñas, sesiones y certificado de la corrida: no sirven después y no quedan en disco. Quedan los registros.
    for (const archivo of readdirSync(DIR_ESTADO))
      if (/^(secretos\.json|sesion-.*\.json|e2e\.(crt|key|pfx))$/.test(archivo)) rmSync(join(DIR_ESTADO, archivo), { force: true })
  }

  try {
    await esperarQueResponda(`http://localhost:${PUERTO_API}/api/health`, procesos[0]!)
    await esperarQueResponda(`${BASE}/`, procesos[1]!)
    await cargarDatos(secretos, provisoria)
  } catch (e) {
    await terminar()
    throw e
  }
  writeFileSync(join(DIR_ESTADO, 'secretos.json'), JSON.stringify(secretos))
  return terminar
}

async function cargarDatos(secretos: Record<Perfil, string>, provisoria: string) {
  const admin = new Cliente()
  await admin.entrar('admin', provisoria, secretos.admin)
  admin.guardarSesion(sesionDe('admin'))

  // Dux falso: token, depósito y la primera lectura.
  await admin.pedir('PUT', '/api/dux/token', { token: TOKEN_DUX_FALSO })
  await admin.pedir('PUT', '/api/dux', { idDeposito: 1, activa: true, frecuenciaMinutos: 10 })
  for (let i = 0; ; i++) {
    const estado = await admin.pedir('GET', '/api/dux/estado') as { enCurso: boolean; ultima: { estado: string } | null }
    if (!estado.enCurso && estado.ultima?.estado === 'Exitosa') break
    if (!estado.enCurso && estado.ultima?.estado === 'Fallida') throw new Error('Falló la lectura del Dux falso.')
    if (i > 120) throw new Error('La lectura del Dux falso no terminó.')
    if (!estado.ultima) await admin.pedir('POST', '/api/dux/sincronizar', { aceptarFaltantes: false }).catch(() => {})
    await new Promise(r => setTimeout(r, 250))
  }
  const envio = await admin.pedir('GET', '/api/stock/lectura?codigo=ENVIO') as { articulos: { id: string }[] }
  await admin.pedir('PUT', `/api/stock/articulos/${envio.articulos[0]!.id}/configuracion`, { ubicacionFijaId: null, noSeGuarda: true })

  const { version } = await admin.pedir('GET', '/api/deposito') as { version: number }
  await admin.pedir('PUT', '/api/deposito', { version, confirmarReimpresion: true, ...PLANO })

  await conectarTiendaNube(admin)

  const perfiles: [Perfil, string][] = [['encargado', 'encargado'], ['recepcion', 'recepcion'], ['armador', 'armador'], ['armador2', 'armador'],
    ['embalador', 'embalador'], ['consulta', 'consulta']]
  for (const [usuario, perfil] of perfiles) {
    await admin.pedir('POST', '/api/usuarios', { nombre: `Prueba ${usuario}`, nombreUsuario: usuario, password: provisoria, perfil, activo: true, ajustes: {} })
    const c = new Cliente()
    await c.entrar(usuario, provisoria, secretos[usuario])
    c.guardarSesion(sesionDe(usuario))
  }
}

/**
 * Las trazas guardan los pedidos (con la cookie) y lo escrito en pantalla (con la contraseña al entrar). Antes de que se
 * suban, se reemplazan por «[oculto]» y se revisa que no quede ninguna.
 */
function taparSecretos(passwords: string[]) {
  const resultados = join(WEB, 'test-results')
  if (!existsSync(resultados)) return
  const cookies = PERFILES.map(p => sesionDe(p)).filter(existsSync)
    .flatMap(f => (JSON.parse(readFileSync(f, 'utf8')) as { cookies: { value: string }[] }).cookies.map(c => c.value))
  const literales = [...passwords, ...cookies].filter(s => s.length >= 8)
  const tapar = (texto: string) => {
    let t = texto.replace(/mororack\.sesion=[^;"\s\\]+/g, 'mororack.sesion=[oculto]')
    for (const s of literales) t = t.split(s).join('[oculto]')
    return t
  }
  const archivos = (dir: string): string[] => readdirSync(dir).flatMap(n => {
    const ruta = join(dir, n)
    return statSync(ruta).isDirectory() ? archivos(ruta) : [ruta]
  })
  for (const archivo of archivos(resultados)) {
    if (archivo.endsWith('.zip')) {
      const zip = new AdmZip(archivo)
      for (const entrada of zip.getEntries()) {
        if (!/\.(trace|network|json|txt|html|stacks)$|^[^.]+$/.test(entrada.entryName)) continue
        const texto = entrada.getData().toString('utf8')
        const tapado = tapar(texto)
        if (tapado !== texto) zip.updateFile(entrada, Buffer.from(tapado, 'utf8'))
      }
      zip.writeZip(archivo)
      const quedan = zip.getEntries().some(e => literales.some(s => e.getData().toString('utf8').includes(s)))
      if (quedan) throw new Error(`Quedó un secreto en ${archivo}.`)
    } else if (/\.(txt|md|json|log)$/.test(archivo)) {
      writeFileSync(archivo, tapar(readFileSync(archivo, 'utf8')))
    }
  }
}

/**
 * La tienda falsa conectada como lo haría un administrador: App ID y secreto, «Conectar» (state + cookie del navegador),
 * la vuelta de Tienda Nube al callback, el diagnóstico, activar y la primera lectura. Antes, tres pedidos: uno para
 * armar (con un producto sin emparejar y un kit), uno ya embalado y uno sin pagar; sólo el primero entra.
 */
async function conectarTiendaNube(admin: Cliente) {
  await enLaTienda(
    { id: 900001, numero: 1, horas: 30, productos: [
      { sku: 'PEL-3', nombre: 'Pelotas x3', cantidad: 1 },
      { sku: 'ZZZ-999', nombre: 'Gorra Empire', cantidad: 1, valores: ['Negro'] },
      { sku: 'KIT-1', nombre: 'Kit de regalo', cantidad: 1, kit: true },
    ] },
    { id: 900002, numero: 2, envio: 'unshipped', productos: [{ sku: 'PEL-3', nombre: 'Pelotas x3', cantidad: 2 }] },
    { id: 900003, numero: 3, pago: 'pending', productos: [{ sku: 'PEL-3', nombre: 'Pelotas x3', cantidad: 1 }] },
  )
  await admin.pedir('PUT', '/api/tiendanube/aplicacion', { idAplicacion: APP_FALSA, secreto: SECRETO_TN_FALSO })
  await autorizarTienda(admin)
  await admin.pedir('POST', '/api/tiendanube/diagnostico')
  await admin.pedir('PUT', '/api/tiendanube/activa', { activa: true })
  await admin.pedir('POST', '/api/tiendanube/revisar')
}

/** El ida y vuelta del navegador: MoroRack → Tienda Nube → callback, con la cookie que deja «Conectar». */
async function autorizarTienda(admin: Cliente) {
  const r = await fetch(`${BASE}/api/tiendanube/conectar`, { method: 'POST', headers: { Cookie: admin.cookie, 'Content-Type': 'application/json' } })
  if (!r.ok) throw new Error(`conectar: ${r.status}`)
  const navegador = r.headers.getSetCookie().find(c => c.startsWith('mororack.tiendanube='))!.split(';')[0]!
  const { url } = await r.json() as { url: string }
  const ida = await fetch(url, { redirect: 'manual' })
  const vuelta = await fetch(ida.headers.get('location')!, { redirect: 'manual', headers: { Cookie: `${admin.cookie}; ${navegador}` } })
  const destino = vuelta.headers.get('location') ?? ''
  if (!destino.endsWith('conectada=1')) throw new Error(`La tienda falsa no quedó conectada (${destino}).`)
}
