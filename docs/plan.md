# Plan de MoroRack

## De dónde sale

La auditoría del depósito pide ordenar y sectorizar desde cero, con ubicaciones codificadas y lectura por código de barras, **antes** de comprar racks o un software complejo. El sistema acompaña ese orden; no lo reemplaza.

| Lo que pide la auditoría o el equipo | Dónde se resuelve |
|---|---|
| Usuarios con distintos permisos | Fase 1 |
| SKU y nombre de los productos desde Dux | Fase 2 |
| Croquis del depósito y vista 3D | Fase 3 |
| Sectores: tenis, pádel, bolsos, indumentaria, accesorios y poca rotación | Fase 3 |
| Código único por ubicación (`P02-E03-N02`) con etiqueta | Fase 3 |
| Ubicación fija por SKU y un solo SKU por gaveta | Fase 4 |
| Pistola lectora | Fases 4, 5, 6 y 7 |
| Pedidos de Tienda Nube por preparar, con su ubicación | Fase 5 |
| Doble control: quien arma no embala | Fase 5 |
| Nada se guarda sin pasar por recepción ni sin etiqueta | Fase 6 |
| Estante de cuarentena | Fase 6 |
| Conteo diario de 15 a 20 ubicaciones clase A | Fase 7 |

## Decisiones propuestas

1. **Dux manda en la cantidad; MoroRack manda en el lugar.** Dux dice cuántas unidades hay en el depósito y MoroRack dónde están. La diferencia se muestra siempre:
   - Dux tiene más que lo ubicado: **sin ubicar** (hay que guardarlo o encontrarlo).
   - Dux tiene menos: **sobrante** (se contó mal, o se vendió y no se descontó del estante).
2. **Sólo lectura al principio.** No se escribe en Dux ni en Tienda Nube. Marcar un pedido como empaquetado en Tienda Nube queda como opción para después de la fase 5.
   - **Única escritura autorizada en Dux:** Bruno la autorizó el 28/12/2026, sólo para ajustes de stock (`POST /v2/ingresos-egresos-stock`) aprobados por un Administrador, por la diferencia y nunca dos veces el mismo. Arranca en Simulación. En Tienda Nube se sigue sin escribir.
3. **El plano son datos, no un dibujo.** El croquis se sube como imagen de fondo y encima se dibujan las estanterías con sus medidas. Los mismos datos arman la vista 2D y la 3D (Three.js), sin modelar nada a mano.
4. **La pistola funciona como teclado.** Una lectora USB o Bluetooth escribe el código y Enter; las pantallas de trabajo se manejan sólo escaneando. No requiere programas ni drivers.
5. **Todo movimiento queda registrado:** quién, cuándo, qué, de dónde y a dónde. El saldo de una ubicación es la suma de sus movimientos.

## Lo que se encontró al empezar

- **La conexión con Dux está en TiendaEmpire**, no en el sistema de césped. Son el cliente de la API v2 (límite de pedidos, reintentos, paginado) y el traductor de ítems, con talle y color. Es de sólo lectura. El equipo confirmó el 22/12/2026 que en TiendaEmpire ya funcionó con el token real.
- **El catálogo es más grande que lo que dice la auditoría:** la auditoría habla de más de 150 SKU; Tienda Nube tiene 4.516 productos (22/12/2026), muchos sin stock. Conviene trabajar sólo con lo que tiene stock en Dux.
- **Tienda Nube ya da lo necesario por pedido:** número, estado de pago y de preparación, SKU, cantidad y forma de envío. El sistema va a necesitar **su propia credencial**: la conexión que usa Claude no sirve para una aplicación publicada.
- **El SKU une todo, pero no alcanza con talles y colores:** en Dux, el talle y el color son detalles de un mismo código. Hay que emparejar SKU más talle y color, o código de barras.

## Fases

Cada fase termina publicada en `develop` y probada antes de pasar a la siguiente.

### Fase 0. Base del proyecto (hecha)

API, web, base, pruebas, CI, Docker y registro de módulos.

### Fase 1. Usuarios y permisos (hecha)

Ingreso, perfiles, permisos por módulo, usuarios y auditoría. El detalle está en el README. Dos cambios respecto de lo planeado:

- **El perfil sigue vivo.** Iba a ser una plantilla que se copiaba; así, un Armador creado hoy no habría recibido los permisos de Pedidos al instalar la fase 5. Se guardan el perfil y las diferencias de cada persona.
- **Los cambios de permisos se aplican en el momento**, sin cerrar la sesión: no se le corta el trabajo a quien está armando un pedido. Desactivar a alguien o cambiarle la contraseña sí la cierra.

### Fase 2. Productos desde Dux (hecha)

Conexión, sincronización y búsqueda, también con la pistola. El detalle está en el README. Se puso en marcha con [puesta-en-marcha.md](puesta-en-marcha.md).

**Primera lectura real (22/12/2026):** 21.763 artículos en 55 segundos, del depósito «Deposito empire». El stock se comparó con Dux y coincide. Lo que dejó para las fases siguientes:

- **549 artículos con stock no tienen código de barras**, pero en ese número hay servicios e insumos (`ENVIO`, bolsas `INSU`), que no se guardan en un estante. La fase 4 necesita poder marcar un artículo como «no se guarda en el depósito», y la sincronización no puede pisar esa marca.
- **29 tienen stock negativo y 27 tienen decimales** (el césped se vende por metro). La fase 4 no puede suponer cantidades enteras ni positivas.
- **Antes de publicar (hecho):** las claves de Data Protection que se guardan en PostgreSQL se cifran con un certificado propio de cada entorno (`DataProtection__Certificado`). Fuera de Development la API no arranca sin él; las claves viejas sin cifrar se siguen leyendo.

### Fase 3. Plano, ubicaciones y 3D (hecha)

Croquis con escala, contorno real, sectores, estanterías y zonas en un editor 2D con deshacer; ubicaciones `P-E-N-C` generadas al guardar; vista 3D; etiquetas Code 128 impresas desde el navegador. El detalle está en el README. Respecto de lo planeado:

- **Las etiquetas no van en PDF:** se imprimen desde el navegador, con las medidas en milímetros. No hace falta QuestPDF ni nada del lado del servidor, y sirve igual para la impresora térmica y para hojas A4.
- **El contorno se sumó al ver el depósito real** (22/12/2026): tiene entrantes por el patio (a la izquierda, entre la sala de arriba y la nave) y por la escalera (a la derecha, arriba). El equipo carga el contorno y las estanterías desde la pantalla.
- **Fluidez del 3D y encuadre móvil.** Con 2.000 ubicaciones se midieron 60 cuadros por segundo en una notebook (Core i7-1260P, Iris Xe) y 56 al simular un celular con el procesador 4 veces más lento. Queda pendiente validar en **Safari con un iPhone físico** la fluidez, los gestos táctiles, las áreas seguras y el teclado nativo al escribir, girar y volver al plano. Al girar la pantalla y plegar o expandir la ficha, verificá que no tape el plano y que se conserven la selección, el zoom y la posición en 2D y 3D.
- **Teclado virtual en Depósito.** En Chromium con Playwright se redujo la altura visible al 57 % para simular el teclado. En 568 × 320 px, con un rack seleccionado, la altura útil del plano 2D pasó de 9 a 122 px. En 3D quedaron 122 px. En 390 × 844 px quedaron 421 px en ambas vistas. Al reducir la tablet de 1180 × 820 a 1180 × 465 px, el campo Pasillo pasó de quedar fuera de vista a verse completo. También se probó el cambio de VisualViewport sin redimensionar la ventana y el fallback sin esa API en escritorio. Son mediciones emuladas.
- **Accesibilidad del plano 2D.** Tab entra y sale con una sola parada. Las flechas recorren muebles, sectores y zonas en el orden del documento. Inicio y Fin van a los extremos. Enter o Espacio seleccionan y Ctrl o Cmd con Espacio permite sumar muebles. El marco azul indica el foco y el naranja la selección. Tras un clic, las flechas vuelven a mover la pieza en edición. Al eliminar con teclado se enfoca la pieza vecina. Al cambiar de planta se recupera el selector o el botón de opciones del celular si el navegador permite almacenamiento de sesión. Se probó el recorrido con 1.000 muebles sintéticos. Falta validar anuncios, foco y activación con NVDA y VoiceOver.
- **Cobertura del menú en Playwright.** Las nueve omisiones preexistentes en `dispositivos-menu.spec.ts` son combinaciones sin ese control. En escritorio se omiten la barra superior de pantallas táctiles y tres casos de la barra inferior de celular. En tablet se omiten esos tres y el menú lateral exclusivo de escritorio. En celular se omite el menú lateral. Las pruebas del plano no agregan omisiones.
- **Encuadre en tablet.** En Playwright con Chromium táctil emulado, sobre 96dd01e y con el mismo rack seleccionado, se comparó el plano 2D con y sin las reglas de encuadre. En horizontal (1180 × 820 px), el borde superior pasó de 348 a 261 px y la altura visible de 472 a 538 px. En vertical (820 × 1180 px), pasó de 367 a 298 px y la altura visible de 706 a 861 px. Se midió desde arriba de la ventana, sin desplazamiento. Queda validar en iPad con Safari y tablet Android los giros, el teclado y los gestos en 2D y 3D.

**Mobiliario modular, planos PDF y perímetro (PR #8, José Moro, 23/12/2026).** Se sumó después de cerrar la fase, sobre la misma colección de estanterías:

- **Cuatro tipos de mueble:** rack metálico (una ubicación por nivel y posición), mueble modular (una por nicho), mueble para cajones (una por nicho, con o sin cajón dibujado) y mesa de despacho, que **no tiene ubicaciones** aunque tenga estante. El tipo de un mueble guardado no se puede cambiar: así una conversión involuntaria no desactiva ubicaciones. Detalle en [mobiliario.md](mobiliario.md).
- **Medidas útiles y distribución interna:** ancho y alto útil por nivel, y excepciones por nivel y posición, separadas de las medidas exteriores. La **calculadora de capacidad es orientativa**: cuenta cajas que entran, sin apilar, y no registra existencias. Detalle en [racks-modulares.md](racks-modulares.md).
- **Perímetro y choques:** los muebles no pueden salir de las paredes ni invadir las **exclusiones** (huecos del plano, como un patio interior). El arrastre en 2D y en 3D frena contra la pared y tiene imán. La API valida el plano entero con `Perimetro.cs`. Detalle en [perimetro.md](perimetro.md).
- **Plano en PDF:** se puede importar un PDF, tomar su contorno y ponerlo a escala.
- **Base:** cuatro migraciones que sólo agregan columnas opcionales (`MedidasUtiles`, `DistribucionInternaRack`, `TiposMobiliario` y `ExclusionesPlano`). No cambian muebles, ubicaciones ni datos.

#### Multiplanta por establecimiento

En **Administrar plantas** se configura el nombre, el nivel físico, la elevación y la función operativa. La migración `Plantas` asignó el plano existente a **Principal · Planta baja** sin cambiar los identificadores de muebles y ubicaciones ni los saldos. La API impide eliminar la planta baja o cualquier planta con muebles activos o ubicaciones.

Cada planta tiene su propio perímetro, exclusiones, sectores, zonas, mobiliario y ubicaciones. Elegí la planta antes de importar un PDF, DXF o imagen. El selector conserva la planta al recargar. **3D conjunto** permite consultar varias plantas según su elevación.

El editor lee y guarda el plano con `GET` y `PUT /api/deposito?plantaId=…`. Sin ese parámetro se usa planta baja por compatibilidad. El croquis y la navegación a etiquetas también usan la planta activa. En Playwright, usá `esPlano` y `esGuardadoPlano` de `web/e2e/ayudas.ts` para reconocer la ruta. Si probás el aislamiento, verificá además el valor de `plantaId` y que el plano de la otra planta siga intacto.

Lo que deja para la fase 4:

- **Una ubicación con mercadería no puede quedar inactiva sin aviso.** Hoy el guardado del plano avisa si cambia una etiqueta pegada; con stock, tiene que avisar también (o frenar) si se quita o se renumera una ubicación que tiene algo guardado.
- **Las ubicaciones se referencian por Id**, nunca por código: el código puede cambiar al renumerar.

### Fase 4. Stock por ubicación (hecha)

El 23/12/2026 el equipo reordenó el pedido: la fase 4 queda en el stock por ubicación y la comparación con Dux pasa a la fase 5, porque sin los pedidos pagados las diferencias no sirven (ver «Qué cambia en el diseño»).

- **Movimientos:** quién, cuándo, artículo (Id), cantidad con hasta tres decimales, desde y hacia (ubicación por Id, o afuera) y motivo (guardar, mover, retirar o deshacer). El saldo es siempre la suma: no se guarda en ningún lado. Nada se edita ni se borra; un disparador de la base rechaza `UPDATE`, `DELETE` y `TRUNCATE` sobre los movimientos.
- **Deshacer:** cualquier movimiento propio de los últimos 10 minutos, una sola vez. Se registra como un movimiento inverso que apunta al original. Es más que «el último» del pedido: si se escanearon tres productos seguidos, se puede deshacer el del medio. Deshacer devuelve la mercadería a donde estaba aunque esa gaveta tenga otro artículo, sin pedir `stock.mezclar`; en ese caso queda marcado en el movimiento y en la auditoría («al deshacer»).
- **Sin duplicados por cortes de wifi:** la web manda un identificador por lectura, que se guarda en el movimiento con índice único. Si llega repetido (la API guardó pero la respuesta se perdió), se devuelve el movimiento original sin crear otro; con otro producto, cantidad o ubicación, es un error. Ante un error de red la web reintenta sola con el mismo identificador y, si no puede, ofrece «Reintentar» o «Descartar».
- **Ubicación fija** opcional por artículo: un nivel, nicho o cajón (desde la carga inicial, también una zona o un sector). Se puede guardar también en otras; al consultar el producto, la fija va primera aunque esté vacía.
- ~~**Un artículo por gaveta**~~ (se sacó en «Stock para la carga inicial»: cualquier producto va en cualquier lugar). Los movimientos que la saltearon conservan su marca en el historial.
- **«No se guarda en el depósito»** en el artículo. No se puede marcar si tiene stock ubicado, y no admite ubicación fija. La sincronización con Dux no toca esta marca ni la fija.
- **Mesas:** no tienen ubicaciones. Escanear su código avisa que no se guarda nada en ellas.
- **La calculadora de capacidad es orientativa:** no frena ningún movimiento.
- **El plano con stock:** si al guardarlo una ubicación con saldo quedaría inactiva, no se guarda, aunque venga la confirmación; se muestra código, artículo y cantidad. Si sólo cambia el código, pide confirmación y el stock sigue en la misma ubicación (se referencia por Id). Si una ubicación fija queda inactiva, se avisa y el artículo se queda sin fija. Todo va en la misma transacción y con el mismo cerrojo que el guardado del plano; los movimientos toman ese cerrojo compartido más uno propio, exclusivo, así dos personas que retiran lo último a la vez no lo sacan dos veces.
- **Pantalla Stock** (computadora, tablet y celular): guardar, mover, retirar y consultar. Primero la ubicación y después los productos; cada lectura suma la cantidad (1 si no se cambia; con coma; «*3» desde la pistola). Las lecturas rápidas hacen cola; si una sale mal, las que esperaban se descartan y se avisa. Mientras haya una elección pendiente (la variante de un código con talles, «otro artículo en la gaveta» o reintentar tras un corte) no se toma ninguna lectura nueva: se avisa que falta elegir y que esa lectura hay que repetirla. Consultar por ubicación o por producto, con «Ver en 3D»: el 3D resalta varias ubicaciones a la vez, también zonas.
- **Permisos:** `stock.ver` (todos los perfiles), `stock.mover` (Encargado, Recepción y Armador) y `stock.configurar` (Encargado). `stock.mezclar` se sacó en la carga inicial.
- **Pruebas de pantalla con Playwright** (`web/e2e`, también en la CI): entrar y salir, qué ve cada perfil, guardar, mover, retirar, consultar y deshacer en rack, modular, cajones y zona, la mesa, las variantes, otro artículo en la gaveta, las lecturas bloqueadas mientras falta elegir o se registra lo elegido, los cortes de red (se cuenta una sola vez; «Reintentar» manda el mismo pedido; cambiar de modo con un movimiento sin confirmar pregunta antes), quitar un nivel y renumerar un pasillo con stock, y el 3D. Desde la fase 4, toda prueba de pantalla va con Playwright; xUnit y Vitest cubren lo que no se ve.
- **Base:** una migración (`StockPorUbicacion`): la tabla de movimientos con sus restricciones, el índice único del identificador de lectura y el disparador, y dos columnas en los artículos.

Lo que deja para la fase 5:

- **La comparación con Dux** («sin ubicar» y «sobrante»), sumando a Dux lo pagado que todavía no salió del estante.
- **El retiro al armar un pedido** es un movimiento `Retirar` más: la fase 5 le agrega el pedido.

### Fase 5. Pedidos de Tienda Nube (hecha; unida a develop)

Pedidos pagados por preparar, con la ubicación de cada producto y el recorrido ordenado. Sólo lectura: no se escribe nada en Tienda Nube (marcar un pedido como embalado sigue siendo una opción para después).

- **Conexión propia** (sólo administradores): una aplicación del portal de socios con `read_orders` y `read_products`. App ID y Client Secret desde la pantalla; el secreto y el token se guardan cifrados como el token de Dux, nunca vuelven por la API ni van a la auditoría (sólo los últimos 4 caracteres). OAuth con `state` aleatorio de un solo uso, 10 minutos, atado al usuario, al sello de la sesión y a una cookie del navegador (se guarda sólo su huella); se marca usado en la misma sentencia que lo busca. Callback `/api/tiendanube/callback`. Si vuelve sin los permisos, o con otra tienda cuando ya hay pedidos leídos, no se conecta.
- **Aplicación a medida (23/12/2026, después de la PARADA 2):** la aplicación del portal no se pudo instalar porque desde el 20/12/2026 Tienda Nube exige una lista de IP permitidas. La opción principal pasa a ser una «aplicación a medida» creada desde el administrador de la tienda: número de tienda y token directo, sin esa restricción. Antes de guardar se prueba el token leyendo `/store`, un pedido y un producto; se muestra el nombre de la tienda para confirmar, y si falta `read_orders` o `read_products` se dice cuál (Tienda Nube responde 403). Cifrado como el de OAuth: nunca vuelve por la API, la auditoría ni los registros. Con la misma tienda es un reemplazo (quedan pedidos, elecciones, revisión, diagnóstico y lectura activa); la primera vez o después de desconectar es una conexión nueva (diagnóstico y después activar). Con otra tienda frena y avisa, haya o no pedidos leídos. Sin webhooks: no hay Client Secret para verificar la firma (lo que llegue se rechaza) y la revisión cada 5 minutos es la fuente, sin depender de `TiendaNube__UrlPublica`. La pantalla muestra la última revisión y la última exitosa, y avisa si pasaron más de 15 minutos sin una exitosa. OAuth queda como alternativa, sin cambios; ahí un 403 con `X-Ip-Allowlist: blocked` muestra la IP de `X-Ip-Allowlist-Client-Ip`, no reintenta y pausa la lectura. Migración `AplicacionAMedidaTiendaNube`: el modo de conexión, el nombre de la tienda y la última revisión exitosa.
- **API:** versión `2025-03` (`https://api.tiendanube.com/2025-03/{tienda}`), con un `User-Agent` propio y el token en `Authorization: Bearer`, como dice la documentación oficial (el pedido decía «Authentication»; ver PARADA 2). Respeta el límite (cubeta de 40, 2 por segundo): los pedidos van de a uno, se deja margen y un 429 espera lo que dice `x-rate-limit-reset`.
- **Diagnóstico** de los últimos 200 pedidos pagados antes de activar: emparejados por código, por talle o color y elegidos; sin emparejar y kits (con SKU, variante, motivo, pedidos y unidades); cuántos pedidos quedarían listos; envío y retiro; ya embalados y anulados. No guarda pedidos ni datos del comprador.
- **Emparejar:** SKU contra el código de Dux. Si hay varios artículos con ese código, primero talle y color juntos, después sólo talle o sólo color; «41.5» y «41,5», mayúsculas, acentos y prefijos como «Talle» dan igual. Casos probados: JO002 en 41.5, 42 y 45; ULTRA102 en Chocolate y Vainilla; BP1027 y BP1028 con un SKU por talle. Ambiguo, sin SKU o con el artículo deshabilitado: «sin emparejar», con el motivo. Kits: «revisar a mano». El encargado (`pedidos.emparejar`) elige el artículo o «no sale del depósito»; se recuerda por el Id de la variante y se aplica a los pedidos abiertos con esa variante que no tienen nada retirado.
- **Lectura:** la carga inicial trae los pagados, abiertos y sin embalar. Después, cada 2 minutos (antes 5; ver «El estado sigue a Tienda Nube»), lo modificado desde la última revisión (con 10 minutos de margen). Los webhooks (`order/created`, `paid`, `updated`, `packed`, `fulfilled`, `cancelled`, `edited`, `voided`) se dan de alta al activar si hay `TiendaNube__UrlPublica`; la firma (`x-linkedstore-hmac-sha256`) se verifica sobre el cuerpo crudo en tiempo constante, se guarda el aviso y se responde enseguida: son sólo un aviso, el pedido se vuelve a leer. En local, sin dirección pública, la revisión es la única fuente.
- **Privacidad:** `store/redact`, `customers/redact` y `customers/data_request` (se cargan en el portal de socios). Del comprador se guarda sólo el nombre; `customers/redact` lo borra de esos pedidos y `store/redact` (o desinstalar) borra todos los nombres y el token. Los pedidos de datos se listan en la pantalla de conexión.
- **Estados:** por preparar, armando, armado, controlado y despachado. **Armar** (`pedidos.armar`): se toma el pedido (una persona a la vez; se libera solo a los 20 minutos sin actividad, o lo libera el encargado), se escanea la ubicación y el producto, y cada lectura es un movimiento `Retirar` con la línea del pedido, con el mismo identificador de lectura que el stock (un corte de wifi no lo cuenta dos veces). Si el producto no es del pedido o ya se sacó todo, frena. **Controlar** (`pedidos.controlar`): se escanea cada producto otra vez; quien armó no controla, salvo un administrador, y queda en el pedido y en la auditoría. **Despachar** (`pedidos.despachar`). Si Tienda Nube lo marca despachado y ya estaba armado, pasa a despachado solo.
- **Casos especiales:** cancelado o cambiado después de sacar: avisa («hay que devolver») y lo que sobra vuelve a una ubicación con un movimiento `Guardar` ligado al pedido. Si cambia algo de un pedido armado, vuelve a por preparar. En la carga inicial los ya embalados o despachados no entran; después, uno despachado sin retiro en MoroRack pasa a despachado y, si tiene stock ubicado, queda «falta registrar de dónde salió» (ver «El estado sigue a Tienda Nube»): no descuenta solo.
- **Comparación con Dux** (`stock.ver`): esperado = stock de Dux + lo pagado que falta sacar (de los pedidos con retiro parcial, sólo lo que falta). «Sin ubicar» (falta guardar), «sobrante» (ubicado de más) y «Dux sin dato». Negativos y decimales se muestran tal cual; lo que no se guarda queda afuera. No cuenta los cancelados ni los que salieron sin registrar.
- **Pantallas** (computadora, tablet y celular): Tienda Nube (aplicación a medida, u OAuth con las direcciones para el portal, diagnóstico, activar, revisar ahora), Pedidos (lista por estado), el pedido (productos con talle y color, cantidad, ubicaciones con saldo ordenadas por código, «sin ubicar» con el stock de Dux, «Ver en 3D», armar, controlar, devolver, elegir artículo) y Comparación con Dux.
- **Pruebas:** xUnit contra un Tienda Nube falso (aplicación a medida: token bueno, inválido, sin permiso de productos, de otra tienda, reemplazo y revocado, sin webhooks, atraso de 15 minutos y que el token no aparezca en ninguna respuesta ni en la auditoría; IP bloqueada con OAuth; OAuth y `state`, permisos, diagnóstico, carga inicial y revisión, webhooks con y sin firma, privacidad, armar y controlar, el administrador que controla lo que armó, cancelado y salió sin registrar, elegir por variante, comparación, límite de pedidos) y Playwright contra otro Tienda Nube falso en Node: la aplicación a medida desde la pantalla (token inválido, sin permiso de productos, otra tienda, el bueno con el nombre de la tienda, revisión sin webhooks, revocado y reemplazo sin perder pedidos, sin el token en la página ni en las respuestas), conectar por OAuth desde la pantalla con un `state` inválido y uno bueno, diagnosticar y activar sin mostrar secretos, lo que entra en la carga inicial, armar (y que otro no pueda), controlar, despachar, elegir artículo, devolver lo de un cancelado, salió sin registrar, la comparación, y la lista y el armado en tablet y celular.
- **Base:** una migración (`PedidosTiendaNube`): conexión, revisión, estados de autorización, diagnósticos, avisos, pedidos, líneas, elecciones por variante y el pedido en los movimientos.

### Stock para la carga inicial (hecha, unida a develop el 24/12)

Tienda Nube en pausa. Para cargar el depósito por primera vez sin escanear cada etiqueta, y con lo que hay en el local.

- **Elegir la ubicación en un 3D chico** (Guardar, Mover y Retirar): tocar un mueble abre su frente con cada nivel, nicho o cajón como un botón grande, con su código y lo que tiene. Sirve para racks con tramos, doble acceso (A, B y compartido, con «Mirando desde A / B»), nichos irregulares (filas por altura), cajones, zonas y sectores. Tocar el piso elige la zona o el sector; un mueble encima gana. Lo elegido se resalta en el 3D y queda como si se hubiera escaneado, para guardar muchos seguidos; escanear sigue igual. Es el mismo `Vista3D` en modo elegir, sin editar, y la ubicación va por Id. No le saca el foco a la pistola. Three.js se baja al abrirlo; en el celular arranca cerrado. Sin plano o sin WebGL, una lista de muebles, zonas y sectores. Con una elección pendiente o un movimiento sin confirmar no se cambia la ubicación. Quien guarda ve el plano (`/api/stock/plano`, con `stock.mover`) pero no lo edita.
- **Cualquier producto en cualquier lugar:** se sacó la regla de un artículo por gaveta, el permiso `stock.mezclar` y su diálogo. Las mesas siguen sin guardar nada.
- **Cada sector es también una ubicación** («SEC-CALZADO», con su etiqueta «Sector Calzado, sin estante exacto»): es una zona interna (tipo `Sector`, con el Id del sector) que el plano no muestra como zona. El código se puede cambiar en el editor; si no, se conserva o se genera. Los sectores que ya existían recibieron la suya en la migración, sin rehacer el plano. Mover, girar o renombrar un sector no cambia su stock; quitarlo con stock se frena, como un mueble o una zona.
- **Zona «Piso o pallet»** (código `PALLET`), para lo que va en el piso.
- **Local:** una marca en el producto (`stock.mover`, auditada; la sincronización con Dux no la pisa). Está físicamente en el local: no tiene ubicación ni movimientos ahí, y puede estar a la vez en el depósito. Lo del local se calcula, nunca se guarda: stock de Dux + lo pagado sin retirar − lo ubicado. Si da negativo, Local 0 y la diferencia como sobrante; si Dux no informa stock, «sin dato». Se muestra «Local: 4 (según Dux)» en Consultar, Productos, el pedido y la comparación (pestaña «En el local»). Un producto Local no queda «sin ubicar». No va junto con «no se guarda en el depósito».
- **Carga inicial** (en Guardar): el avance arriba (productos y unidades ubicados, en el local y por ubicar) y dos pestañas. «Falta ubicar»: filtro, orden y páginas del lado del servidor, sin los Local ni los que no se guardan. «Buscar»: por nombre, SKU, talle o color sin importar acentos, cada variante aparte, con lo que dice Dux y lo que falta. Cada producto tiene «Guardar 12» (todo lo que falta) y «Otra cantidad»; si todavía no se eligió dónde, queda esperando el lugar. Va por la misma cola que la pistola (reintentos, Deshacer, una sola vez aunque se corte el wifi). Guardar más de lo que dice Dux avisa sin frenar. Si lo que falta cambió desde que se vio la lista (otra persona guardó, una venta o un pedido, la sincronización con Dux), no guarda: avisa «Cambió lo que falta ubicar de X: ahora son N, no M. No se guardó nada», sin culpar a nadie porque no se sabe la causa, y pone la lista al día. Desde la lista se marcan varios como Local: los elegidos siguen elegidos al cambiar filtro, orden o página, y antes de marcar se revisan todos (con «no está a la vista» para los que no se ven), con «Sacar» para cada uno.
- **Con lo de José (develop del 23/12):** un nicho con contenedores no admite stock suelto, así que en su frente aparece un botón por contenedor, con su código y lo que tiene. La «carga progresiva con confirmación» de José (sector, marca y categoría, conteos físicos) sigue igual como opción de Guardar; mientras está activa, no se muestra la lista de la carga inicial, para no tener dos a la vez. En la consulta del producto, «pendiente» es lo de José (Dux − ubicado); lo pagado sin retirar va como `pagadoSinRetirar`.
- **«No se guarda» de a varios** (rama `stock-no-se-guarda`; unido a develop, PR #13): desde «Falta ubicar», con los mismos elegidos y la misma revisión que «Local», «Marcar N como no se guarda en el depósito» (sólo `stock.configurar`, auditado uno por artículo, con el cerrojo de stock). No se cambian los que tienen algo ubicado, los «Local» ni los que tienen ubicación fija: vuelven con el motivo. «Sugerir candidatos» busca por el nombre (envío, servicio, flete) y los pasa a la revisión; nunca se marca nada solo. La pestaña «Marcados» muestra los «Local» y los «No se guarda» (también los que Dux ya no habilita) y les quita la marca.
- **Medido** (ver PARADA): la lista con 21.000 artículos y el 3D con 2.000 ubicaciones.
- **Base:** una migración que sólo agrega (`CargaInicialStock`, después de las de José): `Zonas.SectorId` (único, con clave foránea), `Articulos.EnLocal` y una zona con su ubicación por cada sector existente. No se revierte una vez que haya stock en un sector.

Retirar productos que están en el local: ver «Sale del local», más abajo.

### Conciliación, picking agrupado y embalaje por bultos (José, unido a develop el 24/12)

- **Conciliación** (`GET /api/pedidos/comparacion`, `stock.ver`; `Comparacion.Calcular`): por artículo que se guarda, Dux + lo pagado sin retirar (de un pedido a medio retirar, sólo lo que falta) contra lo ubicado. «Por localizar» y «exceso localizado»; con las verificaciones (conteos físicos) de cada ubicación, lo verificado, el faltante y el sobrante físico y lo sin verificar. Lo que está por devolver y lo que salió sin registrar van aparte. Filtros por sector (por las ubicaciones del sector y sus contenedores: elige variantes, no compara un subtotal de sector con todo Dux), marca y categoría del local, búsqueda sin acentos y pestañas. Reconteo: `POST /api/pedidos/comparacion/{id}/revision` (`stock.mover`) pide o resuelve, con una nota de hasta 500 caracteres; va a la auditoría y frena si otra persona ya lo cambió. Exportar trae todas las diferencias, no sólo las primeras.
- **Picking agrupado** (`POST /api/pedidos/lote`, `pedidos.armar`): de 1 a 50 pedidos para uno mismo o, con `pedidos.emparejar`, para un operario activo que pueda armar (`GET /api/pedidos/operarios`). Todo o nada, con el cerrojo de stock; frena si alguno se canceló, ya no está para armar o lo tiene otro (los tomados hace más de 20 minutos sin actividad se liberan). Auditado como «Asignación de picking».
- **Reservas:** se calculan, no se guardan ni generan movimientos: los pedidos tomados reparten los saldos reales de cada ubicación, así la sugerencia de cada uno no cuenta unidades que ya son de otro, y un retiro elige primero la línea que tiene reservado ese lugar.
- **Faltante de picking** (`POST /api/pedidos/{id}/faltante`): quien tiene el pedido informa con una nota que falta una unidad pendiente; queda en la auditoría.
- **Embalaje por bultos** (`POST /api/pedidos/{id}/controles`, en `Embalaje.cs`): el estado del control va en `Pedidos.EmbalajeJson` (migración `BultosPedido`): bultos con su código y contenido por línea, pausa, versión, operario y las lecturas ya hechas por su identificador. Acciones: leer, manual, quitar, nuevo bulto, pausar, continuar, incidencia, resolver y finalizar. Finalizar exige todo lo retirado en bultos, ninguno vacío y sin incidencias; deja la etiqueta de cada bulto para imprimir. No mueve stock.
- **Incidencias:** lo que no es del pedido, lo que excede lo retirado y lo que informa el operario quedan en el control y frenan el final. Las resuelve `pedidos.resolvercontrol` (Encargado) con una nota, auditada.
- **Pruebas:** xUnit (picking agrupado y reservas sin duplicar, bultos que se reanudan sin descontar stock, comparación) y Playwright (picking, incidencias, conciliación y embalaje).

### Sale del local (rama `pedidos-local`; unido a develop el 28/12)

- **Qué es:** en la línea de un producto marcado Local, «Sale del local» con cantidad (`POST /api/pedidos/{id}/lineas/{linea}/local`, `pedidos.armar`). Lo usa quien tiene tomado el pedido, o cualquiera con `pedidos.armar` si salió sin registrar. Una línea puede salir en parte del depósito y en parte del local. No hay ubicación LOCAL ni movimientos: se guarda en `LineasPedido.DelLocal` y cuenta como retirado para armar, embalar, la conciliación y el cálculo del local (`Preparacion.Retirado`).
- **Dux:** si sale más de lo que el local tendría según Dux, avisa («Según Dux en el local hay X, y salen Y. Revisá Dux.») sin frenar; si Dux no informa stock, también avisa.
- **Deshacer y volver:** con `volver`, antes del control se deshace («Deshizo la salida del local»; si estaba Armado vuelve a Armando, tomado por quien deshace). Si el pedido se canceló o cambió y sobra, se confirma «Volvió al local». Ya controlado, embalado o despachado, 409 `estado`.
- **Lecturas:** cada pedido lleva `idLectura`; la misma otra vez (se cortó el wifi) responde `repetido` con el mismo aviso y no se cuenta dos veces; con otra cantidad, 409 `lecturaRepetida`. Todo va a la auditoría por línea (`LineaPedido`), con lo que decía Dux.
- **Salió sin registrar:** se puede decir que salió del local. Si ya no queda nada por registrar (también al marcar «No sale del depósito» o «No se guarda»), `Destrabar` lo cierra como despachado (antes lo salteaba y quedaba trabado), auditado («Salida registrada sin más retiros»).
- **A medio armar que cambia y se embala en la misma lectura:** `Recalcular` llama a `Destrabar` también si Tienda Nube ya lo embaló o despachó; antes quedaba en Armando.
- **Pantalla:** el cuadro lee la línea actual (si se abrió mientras volvía la lectura anterior, muestra lo que de verdad falta y ajusta la cantidad propuesta si nadie la tocó). «Devolver a una ubicación» sólo ofrece lo que salió del depósito.
- **Base:** una migración que sólo agrega (`SaleDelLocal`): `LineasPedido.DelLocal` (numeric 14,3, 0 por defecto).
- **Pruebas:** xUnit (parte y parte, de más, tomado y sin tomar, no Local, wifi, aviso de Dux, deshacer, cancelado que vuelve, salió sin registrar con local, con «No sale del depósito» y con «No se guarda», a medio armar que cambia y se despacha), vitest (`accionesLocal`, `sobraDelDeposito`) y Playwright (`pedidos-local.spec.ts`, con el producto LOCAL-SL del Dux falso).
- **Aclaración del informe del 24/12:** «No sale del depósito» (`NoSeArma`) no se recuerda por variante: vale para esa línea. Sólo se recuerda el artículo elegido. Queda así.

### Ajustes de pedidos (rama `pedidos-ajustes`; unido a develop el 24/12)

- **Pedidos trabados:** `Preparacion.Destrabar` se llama al elegir «No sale del depósito», al marcar «no se guarda» (en la ficha o de a varios) y al leer un cambio de Tienda Nube, además de en cada retiro y devolución. Si no queda nada por sacar, no hay nada por devolver y hubo retiros, el pedido pasa a Armado: `ArmadoPor` es quien hizo el último retiro, y la auditoría («Armado sin más retiros») dice quién hizo el cambio («Tienda Nube» si vino de ahí) y el motivo.
- **Nada para preparar:** pedidos por preparar o armando, completos, sin nada retirado y sin ningún movimiento (por ejemplo, sólo ENVIO). No pasan solos a Armado: la lista y el pedido lo muestran y `POST /api/pedidos/{id}/cerrar` (`pedidos.emparejar`) lo cierra como despachado por esa persona, auditado («Cerrado sin preparar»).
- **Códigos compartidos en el embalaje:** si el código es de varias variantes con unidades pendientes en el pedido, responde 409 `elegirVariante` con las opciones (línea, SKU, talle, color, lo que falta), sin incidencia; la acción `elegir` con la línea la controla y queda en la auditoría con el código leído. Con una sola variante pendiente entra directo. Lo que no es del pedido sigue siendo incidencia.
- **Quien armó no controla** (lo había sacado José): 409 `quienArmo` para cualquier acción de control de quien lo armó, salvo el administrador, que puede y queda registrado («Controló lo que armó»). En la pantalla, quien lo armó ve «Lo armaste vos: lo tiene que controlar otra persona.» y no ve el control; el administrador ve el aviso.
- **Pruebas:** xUnit (los cuatro destrabes conservando quién armó, «nada para preparar» con ENVIO solo y un producto real con ENVIO, código compartido, quien armó y el administrador) y Playwright (`pedidos-ajustes.spec.ts`, y la prueba de embalaje de José vuelve a la regla).
- **Sin cambios de base.**

### Tienda Nube: retiros y emparejado (rama `tiendanube-ajustes`; unido a develop el 28/12, PR #18)

El diagnóstico real de 200 pedidos dio 0 retiros y sólo 107 listos para armar.

- **Retiros:** según la documentación 2025-03, el retiro en un local de la tienda es la orden de despacho (`aggregates=fulfillment_orders`, que ahora se pide siempre) con tipo `pickup` y transportista `locale`. El «Punto de retiro» del correo también es `pickup`, pero con un transportista (`api`, `native`, `custom`): es un envío. Sin órdenes de despacho, los campos del pedido: `shipping_pickup_type` `pickup` con `shipping` `branch` o con `shipping_store_branch_name`. `pickup` solo ya no alcanza (por eso todo daba retiro o nada).
- **Forma de entrega:** se guarda y se muestra siempre el nombre (`Pedidos.FormaEntrega`, de la opción de envío): en la lista, en el pedido y en el diagnóstico, que ahora tiene un desglose por forma de entrega con cómo se clasificó y con qué datos, para revisarlo con los pedidos reales.
- **Parciales:** `partially_packed` y `partially_fulfilled` no son «ya embalado». La carga inicial ya no filtra por envío: entran, y el importador descarta lo embalado o despachado del todo.
- **Emparejar desde el diagnóstico** (`POST /api/tiendanube/diagnostico/elegir`, administrador): los sin emparejar van por Id de variante (dos productos de Tienda Nube con el mismo SKU, como A206 Blue y White, son dos filas), ordenados por cantidad de pedidos, con los artículos de Dux de ese código (talle, color y stock). La sugerencia sale del talle o el color en los valores o el nombre («Series Blue» → Azul, «L/XL» = «L-XL») y la confirma una persona; sin SKU, se busca en Dux. Se recuerda por variante, se aplica a los pedidos abiertos con esa variante (`PedidosEndpoints.RecordarVariante`, el mismo que usa el pedido) y queda en la auditoría.
- **Traer un pedido por número** (`POST /api/tiendanube/pedidos/traer`, administrador): busca con `q` y vale sólo el número exacto; tiene que estar pagado y no anulado, y la lectura activa. Primero muestra qué trae (embalado, despachado, si ya estaba) y con `confirmar` lo trae, aunque Tienda Nube lo tenga embalado, y queda en la auditoría. `Pedidos.TraidoPor`: mientras Tienda Nube no lo despache, «embalado» no lo deja «salió sin registrar».
- **Lista vacía:** `GET /api/pedidos` trae `tiendaNube.estado` (`sinConectar`, `sinActivar`, `sinRevisar`, `conError`, `alDia`) y la pantalla dice por qué no hay pedidos; el detalle del error lo ve sólo el administrador.
- **Base:** una migración que sólo agrega (`FormaEntregaYTraidos`): `Pedidos.FormaEntrega` y `Pedidos.TraidoPor`.
- **Pruebas:** xUnit (local, sucursal, domicilio, sin órdenes de despacho, parciales, A206/A314/B100 con candidatos y sugerencia, elegir antes y después de que lleguen pedidos, traer por número, los estados de la lista vacía), vitest y Playwright (`tiendanube-ajustes.spec.ts`). Los dos Tienda Nube falsos devuelven órdenes de despacho sólo con `aggregates` y buscan con `q`. Todos los datos son inventados.

### El estado de los pedidos sigue a Tienda Nube (rama `tn-estados`; unido a develop el 28/12, PR #20)

Pedidos que quedaban trabados en «Por preparar» porque en Tienda Nube ya figuraban embalados o despachados.

- **Embalado no es «salió»:** `unshipped` deja el pedido en su estado, con la marca «Embalado en Tienda Nube», y se arma normalmente. Lo embalado antes de la carga inicial sigue sin entrar (ya estaba hecho).
- **Despachado o entregado sin retiro en MoroRack** (`ImportadorPedidos.SalioEnTienda`): pasa a Despachado («Tienda Nube»). Si ninguno de los productos que faltan tiene stock ubicado, no hay nada que descontar y se cierra solo (auditoría «se cerró solo»). Si alguno tiene, o si queda una línea sin emparejar (no se sabe qué producto es), queda `SalioSinRegistrar` («Falta registrar de dónde salió», con su filtro en la lista y sin límite de fecha): se registra la ubicación o «Sale del local» sin tomarlo, o el encargado lo cierra sin descontar con el motivo (`POST /api/pedidos/{id}/cerrar-sin-descontar`, permiso nuevo `pedidos.cerrarsindescontar`, sólo Encargado; auditado con lo que faltaba). Nunca se descuenta solo. Al terminar de registrar se conserva que lo despachó Tienda Nube.
- **Conciliación:** mientras falta registrar, lo que falta cuenta como «salida sin registrar» (no se suma a Dux). Al cerrarse solo o sin descontar deja de contar: Dux ya lo descontó y el depósito no cambió, así que si salió del local la diferencia da cero.
- **Los trabados de antes** no se volvían a leer porque Tienda Nube no los modificó. `LecturaTiendaNube.Releer` vuelve a leer por Id los no despachados (y los que falta registrar), de a uno y respetando el límite de consultas: una vez al publicar (`RevisionesTiendaNube.RelecturaEn` vacío) y después cada hora (`TiendaNube:MinutosEntreRelecturas`). Uno que quedó trabado por «embalado» se destraba (auditoría «Destrabado: embalado no es despachado»).
- **Revisión cada 2 minutos** (`TiendaNube:MinutosEntreRevisiones`, nunca menos de 30 segundos): es una sola consulta paginada por fecha.
- **Lista:** se actualiza sola cada 30 segundos sin perder filtro, selección ni posición; dice «Última revisión hace X minutos» y quien arma tiene «Actualizar ahora» (`POST /api/pedidos/actualizar`, `pedidos.armar`; si la última revisión fue hace menos de 30 segundos no vuelve a consultar).
- **Los dos estados:** en la lista y en el pedido, el de MoroRack y el de Tienda Nube (sin embalar, embalado, despachado, entregado, en parte), con desde cuándo. `Pedidos.EstadoDesde` lo pone `AppDbContext` cada vez que cambia el estado (para los de antes se estima con las fechas de cada paso); `Pedidos.EnvioTiendaDesde` es la fecha de modificación de la lectura que trajo el cambio.
- **Base:** una migración que sólo agrega (`EstadosTiendaNube`): `Pedidos.EstadoDesde`, `Pedidos.EnvioTiendaDesde` (se completa para los que ya estaban) y `RevisionesTiendaNube.RelecturaEn`.
- **Pruebas:** xUnit (embalado se arma, despachado sin stock se cierra solo, con stock falta registrar y se cierra sin descontar con la comparación antes y después, registrar la ubicación, trabado de antes que se destraba con la relectura y no se relee dentro de la hora, revisión cada 2 minutos y mínimo, «Actualizar ahora» con permisos y sin consultar dos veces) y Playwright (`tiendanube-estados.spec.ts` en computadora y `dispositivos-estados.spec.ts` en computadora, tablet y celular).

### Minimapa al preparar un pedido (rama `pedidos-minimapa`; unido a develop el 28/12, PR #21)

Al abrir un pedido, incluso antes de tomarlo, se ve dónde está cada producto (`MinimapaPedido.vue`).

- **Un solo mapa** del depósito visto desde arriba: es `PlanoSvg` sin cambios (el editor de José no se tocó), con la zona y el mueble resaltados y, encima, una capa con los puntos numerados en el orden sugerido (`paradasDelPedido` en `pedidos.ts`: el más cercano a la entrada primero y después el más cercano al anterior). Si un producto está en varios lugares, primero el reservado o sugerido, después el que más tiene.
- **Al tocar un producto** el mapa se centra en su lugar y abajo se ve el frente del mueble (`armarFrente`) con el nivel, nicho o cajón marcado. Al lado, en grande, el código y en palabras: sector, pasillo, mueble y nivel, y «Sacá N».
- **Sin mapa** lo que está en el local («Está en el LOCAL») o sin ubicar («Sin ubicar»), dicho con claridad. Quien no puede ver el depósito ve el código y las palabras, sin plano.
- **La pistola manda:** los botones del mapa no toman el foco y el campo de lectura sigue arriba; en el celular el mapa va debajo y no lo tapa. El 3D sigue en su botón.
- **Permiso:** `GET /api/stock/lugares` (el frente de cada mueble) pasa de `stock.mover` a `stock.ver`, porque quien arma o consulta también lo necesita. No cambia nada más.
- **Pruebas:** vitest (orden de las paradas) y Playwright (`dispositivos-minimapa.spec.ts` en computadora, tablet y celular: orden, frente marcado, foco y campo sin tapar).

### El local, fácil de usar (rama `stock-local`; unido a develop el 28/12, PR #22)

Sigue lo decidido: LOCAL no es una ubicación del plano y lo que hay ahí se calcula con Dux. Esto lo hace fácil de usar (`LocalStock.cs`, `LocalView.vue`).

- **Guardar en el LOCAL:** en Stock > Guardar, un botón grande «LOCAL» como destino. Se elige una vez y cada producto escaneado queda marcado «en el local», sin pedir ubicación ni cantidad (`POST /api/stock/local/marcar`). Va por la misma cola de lecturas; un reintento con el mismo identificador no se registra dos veces. «Guardados en el local» tiene Deshacer (`POST /api/stock/local/deshacer`): quita la marca sólo si la puso esa lectura y nadie la cambió después. Escanear una ubicación vuelve a guardar en el depósito.
- **Pasar al local** desde una ubicación (en la consulta del producto o de la ubicación), con cantidad: en una sola operación retira del depósito (un movimiento «Retirar», nota «Pasó al local») y marca Local (`POST /api/stock/local/pasar`). Si se corta el wifi, se reintenta con el mismo identificador y no se retira dos veces. Lo contrario es guardar en el depósito: si después de guardar ya no queda ninguno en el local según Dux, se ofrece quitar la marca.
- **Sección «Local»** en el menú (`/local`, `stock.ver`; `GET /api/stock/local`): los productos marcados, la cantidad según Dux, si también hay en el depósito y dónde, y desde cuándo. Con búsqueda (texto o código de barras), marca, categoría y «también en el depósito» / «sólo en el local».
- **«Falta ubicar» hasta N unidades:** filtro `hasta` en la carga inicial y «Elegir los de la página», para revisar y mandar al local de a varios los que tienen pocas.
- **Base:** una migración que sólo agrega (`LocalDesde`): `Articulos.EnLocalDesde`, completada desde la auditoría para los que ya estaban marcados.
- **Pruebas:** xUnit (marcar de corrido con reintentos y Deshacer, pasar al local con dos reintentos a la vez, la sección con filtros, «hasta N») y Playwright (`dispositivos-local.spec.ts` en computadora, tablet y celular, con un corte de wifi en «Pasar al local»).

### Productos que nunca se exhibieron (rama `stock-exhibidos`; unido a develop el 28/12, PR #23)

Para saber qué productos con stock nunca pasaron por el local (`NuncaExhibidos.cs`, `NuncaExhibidosView.vue`).

- **Primera y última vez en el local:** `Articulos.PrimeraVezLocal` y `UltimaVezLocal` se ponen cada vez que un producto pasa al local (la marca a mano, «Guardar en el LOCAL» o «Pasar al local») y se conservan aunque después se quite la marca. Una lectura de «Guardar en el LOCAL» o un «Pasar al local» que se deshace fue un error y no cuenta (vuelven las fechas de antes).
- **Deshacer «Pasar al local»** (desde «Lo último que hiciste»), en la misma transacción que revierte el movimiento, y el Deshacer de «Guardar en el LOCAL»: la marca y la primera y la última vez se rearman con las marcas y los pases que siguen vigentes, repasados en orden, nunca con la copia de lo que había antes. Una marca sobre algo que ya estaba cuenta como entrada al local si lo que lo había puesto se deshace. Si ya estaba marcado de antes, o queda otro pase o marca vigente, la marca queda; deshechos todos, queda sin marca, sin fechas y como nunca exhibido. La pantalla dice si la quitó o la dejó, y en «Guardados en el local» también se puede deshacer lo que ya estaba.
- **Corte de wifi al guardar en el LOCAL:** si se pierde la respuesta, volver a escanear ese producto reintenta con el mismo identificador. Figura como guardado (no «ya estaba en el local») y se puede deshacer.
- **Lo anterior** se completó desde la auditoría (migración `PrimeraVezLocal`, con `NuncaExhibidos.SqlCompletar`): cada marca «Local» puesta, sin contar las quitadas ni las deshechas, ni los pases al local deshechos. Lo que ya estaba marcado sin rastro en la auditoría cuenta desde su fecha de marca.
- **Listado** (`/local/nunca-exhibidos`, desde la sección Local, `stock.ver`; `GET /api/stock/nunca-exhibidos`): los modelos activos con stock (en Dux o ubicado) que nunca pasaron por el local, con la cantidad, dónde está, la marca y la categoría. Se agrupa por código: si se exhibió un talle o un color, el modelo cuenta como exhibido. El detalle por variante se abre en cada modelo. Con búsqueda (por un código de barras se ve el modelo entero), marca, categoría, exportar (una fila por variante) y «Pasar al local» (desde una ubicación, con cantidad, o sólo la marca si no está ubicado).
- **Desde cuándo hay registro:** la pantalla dice la fecha de la primera entrada de la auditoría; lo exhibido antes no figura.
- **Base:** una migración que sólo agrega (`PrimeraVezLocal`): las dos columnas y los datos completados desde la auditoría.
- **Pruebas:** xUnit (las fechas se conservan al quitar la marca y Deshacer no cuenta, deshacer un pase en sus tres casos, un pase con otra entrada posterior deshechos en los dos órdenes, lo completado desde la auditoría sin los pases deshechos, el agrupado por código con filtros y el detalle) y Playwright (`dispositivos-exhibidos.spec.ts` en computadora, tablet y celular: listado, detalle, exportar, pasar al local, deshacerlo desde Stock y volver a pasarlo; `dispositivos-local.spec.ts` suma el corte de wifi al guardar en el LOCAL).

### Tienda Nube: cierre solo de las líneas sin emparejar y resumen de la relectura (rama `tn-cierre-solo`; unido a develop el 28/12, PR #24)

- **Línea sin emparejar en un pedido despachado en Tienda Nube:** se busca por su código. Si ningún artículo de Dux con ese código tiene stock ubicado, no hay nada que descontar y se cierra solo, como los demás. Si alguno tiene, o si la línea no trae SKU, queda «Falta registrar de dónde salió» y lo decide una persona.
- **Conteo de cada revisión:** la revisión pide desde el último pedido modificado menos un margen de 10 minutos, así que ese pedido vuelve siempre. Se sigue recalculando y reemparejando (el stock o Dux pueden haber cambiado), pero si la fecha de modificación es la misma y nada cambió cuenta como «sin cambios», no como actualizado.
- **Resumen de la relectura:** el registro dice cuántos pedidos se volvieron a leer, cuántos se cerraron solos, cuántos quedan por registrar de dónde salieron (también los que ya estaban marcados) y cuántos volvieron a «Por preparar». La relectura destraba aunque Tienda Nube no los haya modificado.
- **Pruebas:** xUnit de los tres casos de la línea sin emparejar, del pedido que vuelve por el margen y de la relectura con su resumen.

### Sin SKU a la vista (rama `sin-sku`; unido a develop el 28/12, PR #25)

El sistema se maneja por código de barras o por nombre del producto; el SKU (código de Dux) deja de mostrarse.

- **Cómo se nombra un producto** (`NombreArticulo.Visible` en la API, `nombreCompleto` en la web): nombre, talle y color, y el código de barras más chico si tiene (el más corto; a igual largo, el primero en orden). En los pedidos, el nombre de Tienda Nube, con la variante sólo si el nombre no la trae.
- **Si dos productos se ven iguales** en un listado (`nombresDistintos`, `distintivos`) se agrega la marca y después la categoría.
- **Dónde queda el SKU:** sólo donde se empareja con Dux: el diagnóstico de Tienda Nube y «Elegir el artículo de Dux» en un pedido. Los códigos de ubicación no son SKU y quedan.
- **Sacado de** avisos, conflictos y la descripción de la auditoría (lo viejo conserva su texto), Stock, Pedidos, Embalaje, Minimapa, Local, Carga inicial, Productos, Conciliación, Nunca exhibidos y sus exportaciones. En las pantallas de José (ABC, inventario cíclico, recepciones, lotes, ocupación, plano) sólo cambian los textos: en ABC e inventario cíclico «SKU» se ve como «Modelo» (el valor de la API sigue igual). El plano suma el nombre en las ubicaciones fijas (un campo que se agrega).
- **Buscar o escanear el SKU sigue funcionando** en todas las búsquedas, también la de la auditoría, aunque no se muestre.
- **Productos sin código de barras:** filtro «Sin código de barras (N con stock)» en Productos (`sinBarras` y `sinBarrasConStock` en `GET /api/productos`), para completarlos en Dux.
- **Base:** sin migraciones.
- **Pruebas:** xUnit (nombre visible sin el código de Dux y con el código de barras más chico, el filtro y su cantidad, los motivos del emparejador), vitest (`nombreCompleto`, `nombresDistintos`) y Playwright (`sin-sku.spec.ts`: el filtro, dos productos con el mismo nombre que se distinguen por la marca y Consultar por SKU sin mostrarlo; las demás pruebas esperan los nombres nuevos).

### Foto del producto (rama `foto-producto`; unido a develop el 28/12, PR #26)

La foto de Tienda Nube al armar y embalar un pedido, y en Stock al guardar, mover, retirar y consultar (`Fotos.cs`, `FotoProducto.vue`).

- **Sólo lectura y sólo la dirección:** la tabla `FotosTiendaNube` guarda la dirección de la imagen por producto (`IdVariante` 0) y por variante; la imagen la sirve Tienda Nube.
- **De dónde sale:** `GET /products?ids=…&fields=id,images,variants`, de a 30 productos por consulta (lo que permite la documentación). La de cada variante es su `image_id`; si no tiene, la principal del producto (la de menor `position`). No se usa la imagen que trae la línea del pedido: la documentación no dice si es la de la variante.
- **Una vez por día:** después de cada revisión de pedidos se leen primero los productos de los pedidos que todavía no tienen foto leída y después los leídos hace más de un día, hasta 10 consultas por vuelta (`TiendaNube:ConsultasDeFotosPorVuelta`), con la misma espera por el límite de Tienda Nube. Si falla, no frena la lectura de pedidos y se reintenta en la vuelta siguiente. Un producto que Tienda Nube ya no devuelve queda sin foto.
- **En pedidos:** la de la variante, o la del producto si no hay (`GET /api/fotos/pedido/{id}`, aparte del pedido).
- **En Stock:** por el artículo ya emparejado (`GET /api/fotos/articulo/{id}`): las variantes de Tienda Nube emparejadas con él. Si el emparejado es dudoso no se muestra ninguna: si esas variantes dan fotos distintas, o si alguna también está emparejada o elegida para otro artículo.
- **No demora a la pistola:** la dirección se pide después de mostrar lo escaneado, la imagen carga diferida y el botón de la foto no toma el foco. Sin foto, un ícono. Se agranda al tocarla.
- **Base:** una migración que sólo agrega (`FotosTiendaNube`).
- **Pruebas:** xUnit (variante o producto, una vez por día, producto que ya no está, emparejado dudoso por fotos distintas y por una elección para otro artículo, falla de Tienda Nube que no frena los pedidos, direcciones aceptadas) y Playwright (`dispositivos-fotos.spec.ts` en computadora, tablet y celular: armar, embalar, consultar, guardar con la foto demorada sin frenar la pistola, retirar sin foto).

### Conteo y ajuste en Dux (rama `dux-ajustes`, PR #27; queda en Simulación)

La primera escritura en Dux, autorizada por Bruno el 28/12/2026 sólo para ajustes de stock aprobados por un Administrador. En Tienda Nube se sigue sin escribir.

- **Documentación confirmada:**
  - `POST /v2/ingresos-egresos-stock`: `items[]` lleva `cod_item`, `tipo` (INGRESO o EGRESO), `cantidad` y `id_det_item`, «obligatorio si el producto tiene variantes». No acepta talle ni color: las variantes van por `id_det_item` (`Articulo.IdDetalle`). Ante un 503, la documentación pide verificar si se registró antes de reintentar.
  - Los listados de ingresos/egresos y de ajustes (`GET /v2/ajustes-stock`, ítems en `/v2/ajustes-stock/{id}/detalles`) dan las fechas como yyyy-MM-dd, sin hora, en la zona de la cuenta.
  - No dice si `cod_externo` es único ni documenta el encabezado del entorno de pruebas.
- **Un solo depósito en Dux:** local y depósito son el mismo depósito en Dux, y todas las ventas se cargan en el momento.
- **Contar todo** (Stock, al consultar un producto):
  - lee Dux en vivo al abrir y muestra lo que espera (Dux + pagado sin retirar) y lo ubicado;
  - se carga lo real por ubicación (0 vale) y, si está marcado Local, lo del local;
  - pregunta «¿Hay unidades ya vendidas por Mercado Libre o en el local que todavía no salieron?», con 0 por defecto y sin los pedidos de Tienda Nube (ya están en lo pagado sin retirar); no pueden superar lo contado;
  - sin «esto es todo lo que hay» no se registra, y tienen que estar todas las ubicaciones con saldo;
  - al confirmar se relee Dux: si cambió, avisa que hubo una venta o un movimiento, muestra el número nuevo y pide revisar lo contado y confirmar de nuevo;
  - cada ubicación queda como conteo físico (los de José).
- **Ajuste interno:** si un estante no coincide, un movimiento de motivo «Ajuste» (nuevo, al final del enum), sin tocar los anteriores. No se deshace: se cuenta de nuevo.
- **Diferencia con Dux** = depósito + local − vendidas sin salir − (Dux leído en ese momento + pagado sin retirar).
  - Queda como ajuste pendiente (`ConteosTotales`, `AjustesDux`) con quién, cuándo y los números.
  - Sin stock de Dux no se calcula.
  - Al contar se guardan también los números de los ingresos/egresos y ajustes de stock de ese producto de ese día. Si no se pudieron leer, no se aprueba.
- **Sólo vale el último conteo:** un conteo nuevo reemplaza lo pendiente, para contar de nuevo, rechazado, simulado o tomado sin mandar. Al tomar un ajuste se comprueba que sea del último conteo y que no haya otro de ese artículo mandándose o sin confirmar.
- **Aprobación (sólo Administrador, pantalla Dux):**
  - muestra los pendientes con foto, nombre, Dux, contado, vendidas sin salir y la cuenta de la diferencia; las grandes (5 o más, o 20 % o más de lo esperado) se destacan;
  - si el conteo da más que Dux, avisa «Puede haber ventas sin despachar»;
  - muestra cuántos pedidos abiertos tienen productos sin emparejar (no entran en lo pagado sin retirar), con un enlace para resolverlos;
  - no aprueba si Tienda Nube no se revisó con éxito después del conteo;
  - antes de mandar se relee Dux, y pide contar de nuevo en cualquiera de estos casos: cambió el stock; cambió lo pagado sin retirar; aparece un ingreso/egreso o un ajuste de ese producto que no estaba al contar; el conteo tiene más de 24 horas.
- **Envío:**
  - INGRESO o EGRESO por la diferencia, con sucursal y personal elegidos en la pantalla Dux y el depósito de la conexión;
  - `cod_externo` único por ajuste (`MORORACK-AJ-…`);
  - la toma guarda `TomadoEn` y una marca propia, bajo el cerrojo del stock. Una vez tomado, el proceso sigue aunque se cierre el navegador, hasta 3 minutos. Recién a los 10 minutos se da por colgado y se puede retomar (buscando antes en Dux). Uno tomado y sin mandar se puede descartar o reemplazar;
  - justo antes del POST se comprueba en la base que la toma siga siendo suya;
  - ante un 429 no se reintenta: queda para aprobar de nuevo;
  - ante 503, corte o respuesta dudosa se busca el código en Dux; si no aparece queda «Sin confirmar» y «Buscar en Dux y reintentar» vuelve a buscar antes de mandar;
  - 403 y 409 se explican;
  - después se relee Dux y se verifica.
- **Sin Excel ni «cargado a mano»:** la API acepta variantes, así que no hacen falta.
- **Modos:** Simulación (inicial, no sale ningún POST), Prueba (uno solo, de una unidad) y Activo. Cambiarlo es sólo del Administrador, con confirmación, y queda en la auditoría.
- **Base:** dos migraciones que sólo agregan. `AjustesDux` crea las tablas `ConfiguracionesAjustesDux`, `ConteosTotales` y `AjustesDux`. `AjustesDuxRevision` agrega `VendidasSinSalir`, `MovimientosDux`, `TomadoEn` y `Toma`.
- **Pruebas:** siempre con un Dux falso, que devuelve las fechas sin hora como el real.
  - xUnit cubre: variantes, local, pedido pendiente, venta entre el conteo y la aprobación, 503 registrado y no registrado, doble clic, dos administradores, 403, 409, Prueba, modo y Simulación sin POST.
  - xUnit, una prueba por punto de la revisión del 29/12: vendidas sin salir, último conteo, movimientos y ajustes del mismo día, lectura fallida, ajuste trabado, cierre del navegador, 429, toma ajena, Tienda Nube sin revisar, Dux en vivo y sin Excel.
  - Playwright: `ajustes-dux.spec.ts`.

### Versión nueva con MoroRack abierto (rama `version-nueva`)

El 29/12 a las 14:51, al publicarse una versión, alguien con MoroRack abierto fue a Tienda Nube y la pantalla no abrió: el navegador pidió un archivo de la versión anterior que ya no existía.

- **Al navegar:** si falla la carga de una pantalla, se recarga una vez en la dirección a la que iba la persona. Si vuelve a fallar en los 2 minutos siguientes, aparece «Hay una versión nueva o se cortó la conexión» con «Recargar». Nunca hay un bucle: la marca de «ya se recargó» queda en `sessionStorage` y se borra cuando una pantalla abre bien.
- **Sin conexión:** antes de recargar se pregunta al servidor (`HEAD /`). Si no contesta, sólo se avisa.
- **Sin perder trabajo:** si hay cambios sin guardar en el plano, lecturas de la pistola sin enviar o sin confirmar (Stock y armado de pedidos) o un conteo a medio cargar («Contar todo» o cíclico), no se recarga solo: el aviso dice qué se perdería. Los dos conteos van en un diálogo que tapa el menú, así que hoy no se puede cambiar de pantalla con uno abierto; la protección queda por si eso cambia.
- **Servidor:** `index.html` y los demás archivos sin código en el nombre van con `Cache-Control: no-cache`. Los de `/assets` van con `public, max-age=31536000, immutable`. Un archivo de `/assets` que no existe da 404; antes daba 401, o la página entera si no tenía extensión.
- **Pruebas:** xUnit `ArchivosWebTests`, vitest `src/version.test.ts` y Playwright `dispositivos-version.spec.ts` (computadora, tablet y celular, también sin conexión) y `version-nueva.spec.ts` (plano y pistola).

### Base visual y menú lateral (rama `menu-lateral`)

Primer paso del rediseño: cada pantalla tiene que decir en 3 segundos qué hay para hacer. Este paso cambia la base y el menú; el interior de las pantallas sigue igual. El que sigue es el Inicio nuevo (rama `inicio-tablero`).

- **Variables:** en `web/src/style.css` están los colores (verde oscuro, naranja y crema), los espacios, los tamaños de letra (16 px de base, nunca menos de 13 px), los bordes y los estados bien, atención, error y neutro, con contraste AA. `moro-preset.ts` usa los mismos tonos para PrimeVue, con un foco de 2 px. Los nombres de antes (`--tinta`, `--suave`, `--acento`…) siguen andando. `--acento` pasó al naranja oscuro, porque el claro no llegaba a AA como texto sobre crema.
- **Componentes compartidos** (`web/src/shared/ui`): `EncabezadoPantalla`, `Tarjeta` y `EstadoVacio`. Por ahora los usa Inicio.
- **Computadora (más de 64rem):** el menú va al costado, con ícono y texto, en tres grupos. Trabajo diario: Inicio, Pedidos, Stock, Local y Productos. Depósito: Plano y Etiquetas. Administración: Dux, Tienda Nube, Usuarios y Auditoría. Cada persona ve sólo lo que sus permisos dejan, y un grupo vacío no aparece (`web/src/menu.ts`). Se pliega a íconos y muestra el nombre al pasar el mouse o al enfocar, en un cartel fijo al costado que el desplazamiento de la lista no corta. La elección se guarda en ese navegador (`mororack.menu.plegado`). El botón de plegar no se lleva el foco, así que la pistola sigue escribiendo en su campo.
- **Pantallas bajas:** la marca arriba y el pie (usuario, Salir y Plegar) se ven siempre; si falta alto, se desplaza sólo la lista del medio, plegado y abierto, y la sección activa queda a la vista. Debajo de 45rem de alto hay menos aire entre grupos; cada opción sigue midiendo 44 px.
- **Plano en la computadora:** el menú no ocupa lugar, así la barra de herramientas del plano entra en una fila a 1440 px. Se usa la misma barra de arriba de 52 px de la tablet, con «Menú principal», que abre el menú por encima. Se cierra con Escape, tocando afuera o eligiendo una opción, y el foco vuelve al botón salvo que haya un campo en uso. Al salir del plano vuelve el menú al costado como lo dejó la persona. La forma del menú depende de la clase del marco (`con-barra` o `con-lateral`), no del ancho de la pantalla.
- **Tablet y celular:** sigue la barra de arriba de 52 px, porque el plano calcula su alto con ese número, con «Menú principal», que abre el mismo menú. En el celular hay además una barra abajo con Inicio, Pedidos, Stock y Más (abre el menú completo). Se oculta en el plano, con el teclado abierto (el alto visible baja más de 120 px con un campo enfocado) y mientras se arma un pedido. Las pantallas dejan lugar debajo, los avisos flotantes suben y se respetan los bordes seguros del iPhone.
- **Sección activa:** se marca también en las pantallas internas: un pedido abierto marca Pedidos y las etiquetas marcan Etiquetas. La marca es fondo, letra más fuerte y una raya naranja, con `aria-current`.
- **Letra mínima:** se subieron a 13 px los textos chicos de Stock, Pedidos, Carga, Selector de ubicación y Ajustes de Dux. Quedan 6 por debajo de 13 px en el plano y el 3D (`DepositoView` y `web/src/deposito`), que son de José.
- **Pruebas:** vitest `src/menu.test.ts`, Playwright `dispositivos-menu.spec.ts` (computadora, tablet y celular) y `menu-lateral.spec.ts` (1366x650 y 1280x600, plegado y abierto; el plano a 1440 y en pantalla completa). `dispositivos-barra.spec.ts` pasa sin cambios. `sesion.spec.ts` y `tiendanube.spec.ts` ahora buscan «Plano» en lugar de «Depósito» y el menú por su nombre, no por `.barra nav`.

### Fase 6. Recepción y cuarentena

Ingreso de mercadería, etiqueta para lo que no tiene código, sugerencia de ubicación y estante de cuarentena para devoluciones, fallados o sin identificar.

### Fase 7. Conteos y rotación

Clasificación ABC, lista diaria de ubicaciones a contar, registro de diferencias e indicadores: errores por semana, pedidos por día y ubicaciones vacías.

### Fase 26. Escalabilidad 3D (validación de escritorio completada)

Se evaluaron las optimizaciones de transparencia, actualización incremental, apertura y carga diferida del motor con escenas de 10 a 1.000 muebles. El [informe de mediciones](informe-oclusion-nichos.md) detalla el equipo, las escenas y los tiempos de edición y cambio de planta.

**Pendiente** validar en dispositivos móviles físicos, incluido Safari en iPhone, y medir la VRAM y el consumo energético en navegación y reposo.

### Ideas para después

Ventas del local y de Mercado Libre, avisos de reposición, app instalable en el celular, más de un depósito.

## Respuestas del equipo (22/12/2026)

1. **Depósito:** uno solo. En Dux se llama «Deposito empire».
2. **Croquis:** lo preparan para la fase 3.
3. **Equipos:** hay pistola lectora, y se va a usar en computadora, tablet y celular. Toda pantalla de trabajo tiene que andar en las tres.
4. **Venta web:** Dux la descuenta sola, en el momento en que se recibe el pago.
5. **Local:** vende del mismo stock que el depósito, sincronizado por Dux.
6. **Personas:** Pepe (José) y Bruno, administradores. Fabio, usuario.

### Qué cambia en el diseño

- **Un pedido pagado y sin despachar ya no está en el stock de Dux, pero la mercadería sigue en el estante.** Para comparar, a lo de Dux hay que sumarle lo pagado que todavía no salió. Sin eso, cada pedido pendiente aparecería como un sobrante falso. Las diferencias de la fase 4 son definitivas recién con los pedidos de la fase 5.
- **Una venta del local baja el stock de Dux sin decir de qué ubicación salió.** Hay que definir cómo se registra: escanear al retirar del depósito, o tratar el salón como una ubicación más que se repone.
- **Con tres personas, el doble control no siempre se puede cumplir.** Conviene que el administrador pueda armar y controlar el mismo pedido, y que quede registrado.

## Preguntas abiertas

1. **Salón:** ¿está en el mismo lugar que el depósito? ¿La mercadería exhibida se cuenta aparte? (fase 4)
2. **Fabio:** ¿qué hace? ¿Recibe mercadería, arma pedidos, embala? Con eso se elige su perfil.
