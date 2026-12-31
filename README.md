# MoroRack

Sistema de depósito de Empire: dónde está cada producto, qué pedidos faltan preparar y cómo se mueve la mercadería. Lee los productos y el stock de Dux y los pedidos de Tienda Nube.

**Estado:** fase 5 (usuarios, permisos, auditoría, productos desde Dux, plano del depósito en 2D y 3D, ubicaciones, etiquetas, stock por ubicación y pedidos de Tienda Nube). Para instalarlo paso a paso con Claude Code: [docs/puesta-en-marcha.md](docs/puesta-en-marcha.md). El plan y los prompts están en [docs/plan.md](docs/plan.md).

## Arquitectura

La misma que el sistema de césped y TiendaEmpire:

- **API:** ASP.NET Core 9 organizada por funcionalidad (`backend/src/Api/Features/*`).
- **Base:** PostgreSQL 17 con EF Core.
- **Web:** Vue 3, TypeScript y PrimeVue (`web/`).
- **Publicación:** un contenedor en Railway (API y web juntas), con validación previa en GitHub Actions.

Cada funcionalidad es un módulo que implementa `IModulo` (ficha, servicios y endpoints) y se agrega en `Shared/Modulos/CatalogoModulos.cs`. Sumar una nueva no obliga a tocar las demás.

**Menú:** en la computadora va al costado y se pliega a íconos; en tablet y celular se abre desde la barra de arriba, y en el celular hay además accesos abajo (Inicio, Pedidos, Stock y Más). Los colores, espacios y tamaños de letra están como variables en `web/src/style.css` (ver [plan](docs/plan.md#base-visual-y-menú-lateral-rama-menu-lateral)).

## Ejecutar

Requisitos: .NET SDK 9, Node 22 y Docker (o un PostgreSQL propio).

```powershell
docker compose up -d postgres
dotnet user-secrets set "Admin:PasswordInicial" "UNA_CONTRASEÑA_TUYA" --project backend/src/Api
dotnet run --project backend/src/Api
```

La API crea las tablas y, si no hay usuarios, el usuario `admin` con esa contraseña (8 caracteres o más). Al entrar te pide reemplazarla. El `user-secrets` se hace una sola vez y no queda en el repositorio.

En otra terminal:

```powershell
cd web
npm install
npm run dev
```

Web: `http://localhost:5174`. API: `http://localhost:5314`. Los puertos son distintos a los de los otros proyectos para poder tenerlos abiertos a la vez.

## Usuarios y permisos

- **Perfiles:** Administrador, Encargado, Recepción, Armador, Embalador y Consulta (`Shared/Permisos/Perfiles.cs`).
- **Cada módulo declara sus permisos** y qué perfiles los traen (`IModulo.Permisos`). Al instalar uno, los usuarios existentes reciben solos los que le tocan a su perfil.
- **Ajustes por persona:** se guardan sólo las diferencias con el perfil. Se aplican en el momento, sin volver a entrar.
- **Sólo un Administrador maneja usuarios.** Siempre queda al menos uno activo y nadie puede quitarse ese acceso a sí mismo.
- **Los usuarios no se borran, se desactivan:** así el historial siempre dice quién fue.
- **Ingreso:** 5 intentos fallidos bloquean la cuenta 15 minutos. Un administrador la destraba asignando otra contraseña provisoria.
- **Auditoría:** todo cambio en una `Entidad` hecho con sesión queda registrado, sin contraseñas.

En un endpoint nuevo: `.RequerirPermiso("modulo.accion")`. Todo pide sesión, salvo lo marcado con `AllowAnonymous`.

## Productos desde Dux

- **Sólo lectura.** Se leen los ítems habilitados y su stock disponible en el depósito elegido. No se leen precios.
- **Un artículo es lo que se guarda en un estante:** un ítem de Dux o, si tiene talles o colores, cada uno de ellos. Se identifica por `cod_item` más `id_det_item`.
- **Se conecta desde el panel** (Dux, sólo Administrador): se pega el token, se prueba contra Dux y se guarda cifrado; después se elige el depósito. No se lee de variables de entorno ni de `appsettings`.
- **Todo o nada:** si falla una página de Dux, no cambia nada. Si vinieran menos de la mitad de los artículos que había, tampoco: hay que aceptarlo a mano.
- **Lo que deja de venir queda inactivo, nunca se borra:** ubicaciones y movimientos lo van a referenciar.
- **Se actualiza solo** cada 10 minutos (configurable), de a una lectura por vez aunque haya varias instancias.
- **Sin SKU a la vista:** los productos se muestran por nombre, talle, color y el código de barras más chico; el SKU sólo aparece al emparejar con Dux (diagnóstico de Tienda Nube y «Elegir el artículo de Dux»). Buscarlo o escanearlo sigue funcionando. El filtro «Sin código de barras» dice cuántos tienen stock, para completarlos en Dux.
- **La pistola:** en Productos, el campo de búsqueda queda enfocado. Un código exacto muestra sólo ese producto, aunque no tenga stock, y la lectura siguiente reemplaza a la anterior.

`DuxCliente` y `TraductorDux` vienen de TiendaEmpire. Si Dux cambia su formato, se corrige en `TraductorDux` y conviene llevar el arreglo a los dos proyectos.

## Plano del depósito

- **Un plano por sistema**, en metros: X hacia la derecha, Y hacia abajo. Cada pieza (sector, estantería, zona) se ubica por su centro y su giro, en grados y en el sentido de las agujas del reloj. El frente de una estantería es la línea gruesa del 2D.
- **Contorno:** si el depósito no es un rectángulo, se cargan sus puntos en orden (a mano o pegando «x; y», uno por línea, con coma o punto decimal). El ancho y el largo salen del contorno. El aviso «fuera del plano» mira la superficie, no las esquinas: una estantería que cruza un entrante queda afuera aunque sus cuatro esquinas estén adentro.
- **Croquis:** PNG, JPG o WebP de hasta 10 MB. El navegador endereza las fotos de celular y les saca los datos de la cámara antes de subirlas; la API rechaza un JPG que todavía venga girado. La escala se fija marcando dos puntos de una medida conocida.
- **Se guarda entero y de una vez**, con versión: si otra persona guardó mientras tanto, no se pisa nada (409). Deshacer y rehacer funcionan en el navegador hasta guardar.
- **Ubicaciones:** se generan al guardar. `P02-E03-N02` (pasillo, estantería, nivel; el 1 es el de abajo) y `-C01` si el nivel tiene varias posiciones; cada zona tiene su propio código. Una ubicación conserva su Id aunque cambie el código, y nunca se borra: si deja de existir, queda inactiva. Antes de cambiar un código que ya tiene etiqueta pegada, el guardado avisa cuáles hay que reimprimir.
- **Vista 3D:** el mismo documento que el 2D, guardado o no. Three.js se baja sólo al abrirla. Escribir o escanear un código lleva la cámara hasta esa ubicación. Sin WebGL muestra el 2D con un aviso.
- **En el celular el plano sólo se mira.** Se dibuja desde una computadora o una tablet.
- **Permisos:** `deposito.ver` (todos los perfiles), `deposito.editar` (Encargado) y `deposito.etiquetas` (Encargado y Recepción).

### Etiquetas

- Se imprimen **desde el navegador**, con lo guardado: si el editor tiene cambios sin guardar (en cualquier pestaña), no deja imprimir.
- **Code 128** (juego B) y el código en letra grande. Barras negras sobre blanco, con zona de silencio de 10 módulos a cada lado y medidas en milímetros, sin escalar. La barra más fina (módulo) es la más grande que entre en la etiqueta: 0,5, 0,375, 0,33 o 0,25 mm. Si con 0,25 mm no entra, avisa en lugar de achicarla.
- **Rollo térmico** de medida configurable (100 × 50 mm de entrada) o **hoja A4** con varias (70 × 37 mm, 3 × 8, de entrada).
- Al imprimir hay que elegir **escala 100 %** y márgenes «ninguno».
- Se eligen por pasillo, estantería, zona o sólo las pendientes. La etiqueta de prueba lleva el código más largo posible (`P99-E99-N20-C99`) y nunca se marca.
- **«Salieron bien»** marca sólo las tildadas. Se manda el Id y el código de cada una: si el código cambió entre imprimir y confirmar, esa no se marca y se avisa. Queda un registro de auditoría por tanda.

## Stock por ubicación

- **El saldo es la suma de los movimientos** (guardar, mover, retirar, deshacer). Los movimientos no se editan ni se borran: la base lo impide. Un error se corrige con otro movimiento, o deshaciendo uno propio de los últimos 10 minutos (vuelve a su lugar).
- **Cantidades con hasta tres decimales** (el césped va por metro). En pantalla, con coma.
- **Pantalla Stock:** primero la ubicación y después los productos. Si un código tiene varias variantes, hay que elegir antes de seguir escaneando. Cada lectura lleva un identificador: un reintento por un corte de wifi no cuenta dos veces. Cada lectura suma la cantidad del campo (1 de entrada); escaneando «*3» el próximo va por 3. Sirve igual para la carga inicial: una ubicación y muchos productos seguidos.
- **Elegir sin escanear:** en Guardar, Mover y Retirar hay un 3D chico (o una lista, si no hay 3D): tocar un mueble abre su frente con cada nivel, nicho o cajón como un botón; tocar el piso elige la zona o el sector. Lo elegido queda como si se hubiera escaneado. En el celular arranca cerrado.
- **Cualquier producto en cualquier lugar.** Cada sector es también una ubicación («SEC-CALZADO»), y hay zonas «Piso o pallet». Las mesas no tienen ubicaciones.
- **Carga inicial** (en Guardar): el avance, «Falta ubicar» (lo que Dux dice que hay y no está ubicado, con filtro, orden y páginas) y «Buscar» sin acentos. Cada producto tiene «Guardar 12» (todo lo que falta) u otra cantidad; si otra persona ubicó parte mientras tanto, avisa y no guarda de más.
- **Local:** lo marcado «Local» está en el local, sin ubicación. Lo que hay ahí se calcula: stock de Dux + lo pagado sin retirar − lo ubicado, y se muestra «Local: 4 (según Dux)». Se marca desde el producto o de a varios en «Falta ubicar», con el filtro «hasta N unidades» (`stock.mover`). En Guardar, el botón «LOCAL» marca de corrido lo que se escanea, con Deshacer; «Pasar al local» retira de una ubicación y marca en una sola operación; al deshacerlo desde «Lo último que hiciste» también se quita la marca si la puso ese pase, y la pantalla dice si la quitó o la dejó. La sección «Local» del menú muestra lo que está ahí, cuánto según Dux, si también hay en el depósito y desde cuándo. Desde ahí, «Nunca se exhibieron» lista los productos con stock que nunca pasaron por el local, agrupados por código (si se exhibió un talle o un color, el modelo cuenta), con el detalle por variante, filtros, exportar y «Pasar al local»; la primera y la última vez en el local se conservan aunque se quite la marca.
- **Ubicación fija** opcional (un nivel, nicho, cajón, zona o sector) y marca **«no se guarda en el depósito»**, desde la consulta del producto (`stock.configurar`), o de a varios desde la carga inicial (con sugerencias por el nombre, como envíos o fletes, que confirma una persona). Dux no las pisa. En la carga inicial, la pestaña «Marcados» muestra los «Local» y los «No se guarda» y les quita la marca.
- **El plano no deja inactiva una ubicación con stock**, aunque se confirme; renumerar con stock pide confirmación y el stock sigue en su lugar.
- **Permisos:** `stock.ver` (todos), `stock.mover` (Encargado, Recepción, Armador) y `stock.configurar` (Encargado).

## Pedidos de Tienda Nube

MoroRack lee los pedidos pagados; nunca escribe en Tienda Nube. Del comprador guarda sólo el nombre.

- **Conexión con una aplicación a medida** (pantalla **Tienda Nube**, sólo administradores; es la opción principal): se crea desde el administrador de la tienda con lectura de pedidos y de productos (`read_orders` y `read_products`), y se cargan el número de tienda y el token de acceso. Antes de guardarlo, MoroRack lo prueba leyendo la tienda, un pedido y un producto, y muestra el nombre de la tienda para confirmar que es la correcta; si falta un permiso, dice cuál. El token se guarda cifrado, como el de Dux, y nunca vuelve por la API ni va a la auditoría ni a los registros (sólo se ven los últimos 4 caracteres). Se puede reemplazar sin perder pedidos, emparejados ni la última revisión; si el token es de otra tienda, no se guarda nada y avisa. Con esta aplicación no hay webhooks (no hay Client Secret para verificar la firma).
- **Conexión por el portal de socios (OAuth, alternativa):** una aplicación propia del portal de socios. Se cargan el App ID y el Client Secret y se toca **Conectar**: Tienda Nube pide autorizar y vuelve a `/api/tiendanube/callback`. El `state` es de un solo uso, vence en 10 minutos y sólo vale para la misma sesión y el mismo navegador. Desde el 20/12/2026 Tienda Nube exige una [lista de IP permitidas](https://tiendanube.dev/api/guides/ip-allowlist) para estas aplicaciones: si bloquea a MoroRack (403 con `X-Ip-Allowlist: blocked`), la pantalla muestra la IP con la que sale, no reintenta y pausa la lectura.
- **Diagnóstico antes de activar:** lee los últimos 200 pedidos pagados y los empareja con Dux sin guardar nada. Dice cuántos quedarían listos, qué SKU no se emparejan solos y cuáles son kits, y cómo se clasificó cada forma de entrega (retiro en el local o envío, con los datos que se usaron). Los productos sin emparejar se resuelven ahí mismo, por variante: se muestran los artículos de Dux con talle, color y stock, con una sugerencia que confirma una persona. Para activar la lectura hace falta un diagnóstico posterior a la última conexión.
- **Conteo y ajuste en Dux (en Simulación):** «Contar todo» en Stock lee Dux en vivo, corrige los estantes con un movimiento «Ajuste», resta lo vendido que todavía no salió y deja la diferencia con Dux pendiente (vale sólo el último conteo). Un Administrador la aprueba en la pantalla Dux; recién en modo Prueba o Activo se manda a Dux como ingreso o egreso por la diferencia, una sola vez y verificándolo después. Es la única escritura en Dux (autorizada el 28/12/2026).
- **Foto del producto:** al armar, al embalar y en Stock (guardar, mover, retirar, consultar) se ve la foto de Tienda Nube: la de la variante o, si no hay, la del producto. Se guarda sólo la dirección y se actualiza una vez por día, de a 30 productos por consulta. En Stock sale del artículo emparejado; si el emparejado es dudoso no se muestra ninguna. Sin foto, un ícono; se agranda al tocarla y no le saca el foco a la pistola.
- **Retiro o envío:** retiro es sólo el retiro en un local de la tienda (por ejemplo «Empire Padel»); una sucursal del correo («Punto de retiro») es un envío. Siempre se muestra el nombre de la forma de entrega.
- **Traer un pedido por número** (sólo el administrador, desde Pedidos): un pedido pagado que no entró solo, aunque en Tienda Nube figure embalado. Muestra qué trae, pide confirmar y queda en la auditoría. Si la lista de pedidos está vacía, dice por qué: sin conectar, sin activar, con error o al día.
- **Lectura:** la primera vez trae los pagados sin embalar (los ya embalados o despachados no entran; los embalados o despachados en parte, sí); después revisa cada 2 minutos lo modificado (`TiendaNube__MinutosEntreRevisiones`, nunca menos de 30 segundos) y, una vez al publicar y después cada hora, vuelve a leer por Id los que no están despachados, sin depender de `TiendaNube__UrlPublica`. La pantalla muestra la hora de la última revisión y de la última exitosa, y avisa si pasaron más de 15 minutos sin una exitosa. Si el token es inválido o lo revocaron, avisa que hay que cargar uno nuevo. Sólo con OAuth y `TiendaNube__UrlPublica` se dan de alta webhooks de pedidos: sólo avisan que hay algo nuevo, la firma se verifica sobre el cuerpo crudo y se responde enseguida.
- **Emparejar:** el SKU contra el código de Dux; si hay varios artículos con ese código, por talle y color («41.5» y «41,5», mayúsculas y acentos dan igual). Lo ambiguo o sin código queda «sin emparejar» y lo resuelve el encargado; el artículo elegido se recuerda por la variante de Tienda Nube («No sale del depósito» no se recuerda: vale sólo para esa línea). Los kits se revisan a mano.
- **Pantallas Pedidos** (computadora, tablet y celular): la lista por estado (por preparar, armando, armado, controlado, despachado) con número, antigüedad, productos y envío o retiro. En el pedido, cada producto con sus ubicaciones con saldo, ordenadas por código, y «Ver en 3D». **Armar:** se toma el pedido (uno a la vez por pedido), se escanea la ubicación y el producto, y cada lectura es un retiro de stock con el pedido; si no coincide, frena. **Controlar:** se vuelve a escanear cada producto; no lo controla quien lo armó (ni siquiera un encargado), salvo un administrador, y queda registrado.
- **Casos especiales:** si se cancela o cambia después de sacar mercadería, avisa y pide devolverla a una ubicación. «Embalado» en Tienda Nube no es «salió»: el pedido sigue en su estado, con la marca «Embalado en Tienda Nube», y se arma normalmente. Si Tienda Nube lo despacha o lo entrega y en MoroRack falta retirar algo, pasa a Despachado: si ninguno de sus productos tiene stock ubicado se cierra solo (queda en la auditoría); si alguno tiene (una línea sin emparejar se busca por su código; sin SKU, siempre), lleva la marca «Falta registrar de dónde salió» (con su filtro en la lista). Se registra la ubicación o el local, o el encargado lo cierra sin descontar, con el motivo. Nunca se descuenta solo.
- **Los dos estados:** en la lista y en el pedido se ven el estado de MoroRack y el de Tienda Nube, y desde cuándo. La lista se actualiza sola cada 30 segundos sin perder el filtro, lo elegido ni la posición, dice «Última revisión hace X minutos» y quien arma tiene «Actualizar ahora».
- **Minimapa:** al abrir un pedido, incluso antes de tomarlo, un mapa del depósito visto desde arriba con los puntos numerados en el orden sugerido; al tocar un producto se centra en su lugar y muestra el frente del mueble con el nivel, nicho o cajón marcado, y en grande el código, dónde es en palabras y cuántas sacar. Lo del local o sin ubicar se dice sin mapa. No le saca el foco a la pistola.
- **Sale del local:** en un producto marcado Local, quien arma el pedido indica cuánto sale del local (una línea puede salir en parte del depósito y en parte del local). No mueve stock del depósito, pero cuenta como sacado para armar, embalar, la conciliación y el cálculo del local. Si sale más de lo que el local tendría según Dux, avisa sin frenar. Se deshace antes del control; si el pedido se cancela o cambia, se confirma «Volvió al local». Un corte de wifi no lo cuenta dos veces y queda en la auditoría. También vale para un pedido que salió sin registrar: si ya no queda nada por registrar, queda despachado.
- **Pedidos trabados:** además de cada retiro, se vuelve a mirar el pedido al elegir «No sale del depósito», al marcar un producto «no se guarda en el depósito» (de a uno o de a varios) y cuando cambia en Tienda Nube. Si no queda nada por sacar y hubo retiros, pasa a Armado con quien hizo los retiros como quien lo armó (no quien hizo el cambio), y queda en la auditoría («Armado sin más retiros»). Si nunca hubo nada para sacar (por ejemplo, sólo el envío), se muestra «Nada para preparar» y lo cierra una persona con `pedidos.emparejar` («Cerrar el pedido»): queda despachado por ella y auditado.
- **Picking agrupado:** se toman hasta 50 pedidos de una vez, para uno mismo o, el encargado, para otro operario que pueda armar. Queda en la auditoría como «Asignación de picking».
- **Reservas:** salen de los pedidos tomados y de los saldos reales, sin movimientos: cada pedido sabe qué le toca de cada ubicación («Siguiente sugerida») y dos pedidos no cuentan la misma unidad. Si falta algo en el estante, quien arma informa un **faltante de picking** con una nota (auditado).
- **Embalaje por bultos:** controlar es llenar bultos. Cada lectura entra en el bulto actual; se abre otro bulto, se carga o se quita a mano, se pausa y se reanuda (también otra persona). Cada lectura lleva su identificador (un corte de wifi no la cuenta dos veces) y la versión del control (si cambió, frena). Al finalizar queda la etiqueta de cada bulto, con código de barras, para imprimir. No descuenta stock: eso pasó al retirar.
- **Códigos compartidos en el embalaje:** si el código escaneado es de varias variantes del pedido (por ejemplo, el código de la zapatilla y no el de un talle), no es una incidencia: se muestran las del pedido con talle, color y lo que falta, el embalador elige y queda registrado («Embalaje · elegir»). Si queda una sola variante del pedido con ese código, entra directo.
- **Incidencias de embalaje:** un producto que no es del pedido, más de lo retirado o un faltante informado frenan el «Finalizar embalaje» hasta que un encargado (`pedidos.resolvercontrol`) las resuelve con una nota.
- **Comparación con Dux (conciliación)** (desde Pedidos, `stock.ver`): por artículo, lo esperado en las ubicaciones es el stock de Dux más lo pagado que falta sacar; contra lo ubicado da «por localizar» (sin ubicar) y «exceso localizado» (sobrante), con negativos y decimales. Con los conteos físicos muestra lo verificado, el faltante y el sobrante físico y lo que falta verificar. Filtros por sector (elige variantes: nunca compara un subtotal de un sector con todo Dux), marca, categoría y búsqueda, y pestañas por tipo de diferencia (sin ubicar, sobrante, físico, pendientes, reconteo, diferencias, sin dato, en el local). Pedir un reconteo y resolverlo (`stock.mover`) queda en la auditoría con la nota. Las diferencias se exportan. Lo que no se guarda no cuenta y lo «Local» no queda sin ubicar.
- **Permisos:** `pedidos.ver` (todos), `pedidos.armar` (Encargado, Armador), `pedidos.controlar` y `pedidos.despachar` (Encargado, Embalador), `pedidos.emparejar` y `pedidos.resolvercontrol` (Encargado).

## Registro

Fuera de Development, Entity Framework y `HttpClient` escriben sólo advertencias y errores. Cada sincronización con Dux deja una línea con el resultado, los artículos leídos y la duración.

## Migraciones

```powershell
dotnet tool restore
dotnet ef migrations add NombreDelCambio --project backend/src/Api --output-dir Migrations
```

Se aplican al arrancar la API. La CI falla si el modelo cambió y falta la migración.

## Pruebas

```powershell
docker compose up -d postgres-pruebas
$env:TEST_SQL_CONNECTION = "Host=localhost;Port=5435;Database=postgres;Username=postgres;Password=MoroRack_Test_2026"
dotnet test
cd web; npm test
```

- **xUnit** (`dotnet test`) y **Vitest** (`npm test`): lo que no se ve en pantalla, como permisos, cerrojos, la base y la lógica de las lecturas.
- **Playwright** (`npm run test:e2e`, en `web/e2e`): todas las pruebas de pantalla. Arman una base temporal `mororack_e2e_*` en postgres-pruebas (nunca la base de todos los días ni Railway), compilan y levantan una API (puerto 5390), la web (5190), un Dux falso (5391) y un Tienda Nube falso (5392), y cargan sus propios datos: plano, usuarios por perfil, catálogo y la tienda conectada con sus pedidos. Corren en tamaño computadora, tablet y celular; la pistola se simula escribiendo el código y Enter, también con lecturas muy seguidas. Al terminar borran la base y las contraseñas de la corrida. Si una falla, quedan la traza y la captura en `web/test-results`, con contraseñas y cookies tapadas.
- **Mediciones de la carga inicial:** `RendimientoCargaTests` (xUnit, 21.000 artículos y 2.000 ubicaciones: escribe los tiempos en la salida, `dotnet test --logger "console;verbosity=detailed"`) y `e2e/medicion-carga.spec.ts` (el 3D del selector con 2.000 ubicaciones; los tiempos quedan como anotaciones).

```powershell
cd web
npx playwright install chromium   # la primera vez; o $env:E2E_CANAL = "msedge" para usar el Edge instalado
npm run test:e2e
```

En la CI corren las tres: si Playwright falla, las trazas se guardan como artefacto (`playwright-trazas`).

## Producción

Variables del servicio (en Railway, pestaña **Variables** del servicio de la app):

| Variable | Para qué | Si falta |
|---|---|---|
| `DATABASE_URL` o `ConnectionStrings__Default` | La base. En Railway, una referencia a la Postgres del proyecto por la red privada (`${{Postgres.DATABASE_URL}}`). | No arranca. |
| `DataProtection__Certificado` | Certificado PFX en base64, propio de cada entorno, que cifra las claves de la sesión y del token de Dux guardadas en la base. | Fuera de Development no arranca y el registro nombra la variable. |
| `DataProtection__CertificadoPassword` | La contraseña del PFX, sólo si tiene. | — |
| `TiendaNube__UrlPublica` | Sólo para OAuth: la dirección pública de la app (`https://…up.railway.app`), para el callback y los webhooks. Con una aplicación a medida no hace falta. | El callback usa la dirección del pedido y no se dan de alta webhooks: los pedidos llegan igual, por la revisión cada 2 minutos. |
| `TiendaNube__UserAgent` | El `User-Agent` que se manda a Tienda Nube (lo piden con un contacto). | `MoroRack (https://github.com/bvocos/MoroRack)`. |
| `TiendaNube__MinutosEntreRevisiones` | Cada cuánto revisar los pedidos modificados. | 5. |
| `Admin__PasswordInicial` | Contraseña provisoria del usuario `admin`, sólo para el primer arranque (8 caracteres o más). Se cambia al entrar. | No se crea ningún usuario y el registro lo avisa. |

Para generar el certificado (Git Bash; el PFX no lleva contraseña y se guarda fuera del repositorio):

```bash
openssl req -x509 -newkey rsa:2048 -nodes -keyout dp.key -out dp.crt -days 3650 -subj "/CN=MoroRack produccion"
openssl pkcs12 -export -inkey dp.key -in dp.crt -out dp.pfx -passout pass:
base64 -w0 dp.pfx   # esto es lo que va en DataProtection__Certificado
```

Guardá el PFX en un lugar seguro, aparte de la base. **Si se pierde o se cambia el certificado**, las claves guardadas ya no se pueden abrir: todos tienen que volver a entrar y un administrador tiene que volver a cargar el token de Dux y el de Tienda Nube (o el Client Secret, y volver a conectar la tienda con OAuth). Los datos de la base no se pierden. Las claves que existían antes de usar el certificado (sin cifrar) se siguen leyendo; las nuevas se guardan cifradas. El vencimiento del certificado no impide usarlo.

En Development no hace falta certificado: las claves se guardan sin cifrar, como hasta ahora.

**Versiones nuevas:** `index.html` se revisa siempre con el servidor (`no-cache`). Los archivos de `/assets` llevan un código en el nombre y se guardan un año (`immutable`). Uno que ya no existe da 404. Si alguien tenía MoroRack abierto y una pantalla no carga, la web recarga una sola vez en esa dirección. Si hay trabajo sin guardar, no recarga y avisa (ver [plan](docs/plan.md)).

La API confía en los encabezados del proxy: el esquema sale de `X-Forwarded-Proto` y la IP del cliente de `X-Real-IP`, que escribe el borde de Railway. `X-Forwarded-For` no se usa: ahí la última IP es la de un proxy interno compartido, y el límite de intentos de entrada (30 cada 5 minutos) es por IP.

Las contraseñas de `docker-compose.yml` y de la CI son sólo para bases locales y descartables. La CI arranca la imagen con un certificado generado en el momento.
