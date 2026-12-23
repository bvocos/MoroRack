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
- **Fluidez del 3D:** con 2.000 ubicaciones, 60 cuadros por segundo en una notebook (Core i7-1260P, Iris Xe) y 56 simulando un celular con el procesador 4 veces más lento. Falta probarlo en un celular real.

**Mobiliario modular, planos PDF y perímetro (PR #8, José Moro, 23/12/2026).** Se sumó después de cerrar la fase, sobre la misma colección de estanterías:

- **Cuatro tipos de mueble:** rack metálico (una ubicación por nivel y posición), mueble modular (una por nicho), mueble para cajones (una por nicho, con o sin cajón dibujado) y mesa de despacho, que **no tiene ubicaciones** aunque tenga estante. El tipo de un mueble guardado no se puede cambiar: así una conversión involuntaria no desactiva ubicaciones. Detalle en [mobiliario.md](mobiliario.md).
- **Medidas útiles y distribución interna:** ancho y alto útil por nivel, y excepciones por nivel y posición, separadas de las medidas exteriores. La **calculadora de capacidad es orientativa**: cuenta cajas que entran, sin apilar, y no registra existencias. Detalle en [racks-modulares.md](racks-modulares.md).
- **Perímetro y choques:** los muebles no pueden salir de las paredes ni invadir las **exclusiones** (huecos del plano, como un patio interior). El arrastre en 2D y en 3D frena contra la pared y tiene imán. La API valida el plano entero con `Perimetro.cs`. Detalle en [perimetro.md](perimetro.md).
- **Plano en PDF:** se puede importar un PDF, tomar su contorno y ponerlo a escala.
- **Base:** cuatro migraciones que sólo agregan columnas opcionales (`MedidasUtiles`, `DistribucionInternaRack`, `TiposMobiliario` y `ExclusionesPlano`). No cambian muebles, ubicaciones ni datos.

Lo que deja para la fase 4:

- **Una ubicación con mercadería no puede quedar inactiva sin aviso.** Hoy el guardado del plano avisa si cambia una etiqueta pegada; con stock, tiene que avisar también (o frenar) si se quita o se renumera una ubicación que tiene algo guardado.
- **Las ubicaciones se referencian por Id**, nunca por código: el código puede cambiar al renumerar.

### Fase 4. Stock por ubicación (hecha)

El 23/12/2026 el equipo reordenó el pedido: la fase 4 queda en el stock por ubicación y la comparación con Dux pasa a la fase 5, porque sin los pedidos pagados las diferencias no sirven (ver «Qué cambia en el diseño»).

- **Movimientos:** quién, cuándo, artículo (Id), cantidad con hasta tres decimales, desde y hacia (ubicación por Id, o afuera) y motivo (guardar, mover, retirar o deshacer). El saldo es siempre la suma: no se guarda en ningún lado. Nada se edita ni se borra; un disparador de la base rechaza `UPDATE`, `DELETE` y `TRUNCATE` sobre los movimientos.
- **Deshacer:** cualquier movimiento propio de los últimos 10 minutos, una sola vez. Se registra como un movimiento inverso que apunta al original. Es más que «el último» del pedido: si se escanearon tres productos seguidos, se puede deshacer el del medio. Deshacer devuelve la mercadería a donde estaba aunque esa gaveta tenga otro artículo, sin pedir `stock.mezclar`; en ese caso queda marcado en el movimiento y en la auditoría («al deshacer»).
- **Sin duplicados por cortes de wifi:** la web manda un identificador por lectura, que se guarda en el movimiento con índice único. Si llega repetido (la API guardó pero la respuesta se perdió), se devuelve el movimiento original sin crear otro; con otro producto, cantidad o ubicación, es un error. Ante un error de red la web reintenta sola con el mismo identificador y, si no puede, ofrece «Reintentar» o «Descartar».
- **Ubicación fija** opcional por artículo: un nivel, nicho o cajón, nunca una zona. Se puede guardar también en otras; al consultar el producto, la fija va primera aunque esté vacía.
- **Un artículo por gaveta** en racks, modulares y cajones. En las zonas (recepción, cuarentena) se mezcla. Saltear la regla pide `stock.mezclar` (Encargado) y queda en el movimiento y en la auditoría. La excepción es deshacer (ver arriba).
- **«No se guarda en el depósito»** en el artículo. No se puede marcar si tiene stock ubicado, y no admite ubicación fija. La sincronización con Dux no toca esta marca ni la fija.
- **Mesas:** no tienen ubicaciones. Escanear su código avisa que no se guarda nada en ellas.
- **La calculadora de capacidad es orientativa:** no frena ningún movimiento.
- **El plano con stock:** si al guardarlo una ubicación con saldo quedaría inactiva, no se guarda, aunque venga la confirmación; se muestra código, artículo y cantidad. Si sólo cambia el código, pide confirmación y el stock sigue en la misma ubicación (se referencia por Id). Si una ubicación fija queda inactiva, se avisa y el artículo se queda sin fija. Todo va en la misma transacción y con el mismo cerrojo que el guardado del plano; los movimientos toman ese cerrojo compartido más uno propio, exclusivo, así dos personas que retiran lo último a la vez no lo sacan dos veces.
- **Pantalla Stock** (computadora, tablet y celular): guardar, mover, retirar y consultar. Primero la ubicación y después los productos; cada lectura suma la cantidad (1 si no se cambia; con coma; «*3» desde la pistola). Las lecturas rápidas hacen cola; si una sale mal, las que esperaban se descartan y se avisa. Mientras haya una elección pendiente (la variante de un código con talles, «otro artículo en la gaveta» o reintentar tras un corte) no se toma ninguna lectura nueva: se avisa que falta elegir y que esa lectura hay que repetirla. Consultar por ubicación o por producto, con «Ver en 3D»: el 3D resalta varias ubicaciones a la vez, también zonas.
- **Permisos:** `stock.ver` (todos los perfiles), `stock.mover` (Encargado, Recepción y Armador), `stock.mezclar` y `stock.configurar` (Encargado).
- **Pruebas de pantalla con Playwright** (`web/e2e`, también en la CI): entrar y salir, qué ve cada perfil, guardar, mover, retirar, consultar y deshacer en rack, modular, cajones y zona, la mesa, las variantes, otro artículo en la gaveta, las lecturas bloqueadas mientras falta elegir o se registra lo elegido, los cortes de red (se cuenta una sola vez; «Reintentar» manda el mismo pedido; cambiar de modo con un movimiento sin confirmar pregunta antes), quitar un nivel y renumerar un pasillo con stock, y el 3D. Desde la fase 4, toda prueba de pantalla va con Playwright; xUnit y Vitest cubren lo que no se ve.
- **Base:** una migración (`StockPorUbicacion`): la tabla de movimientos con sus restricciones, el índice único del identificador de lectura y el disparador, y dos columnas en los artículos.

Lo que deja para la fase 5:

- **La comparación con Dux** («sin ubicar» y «sobrante»), sumando a Dux lo pagado que todavía no salió del estante.
- **El retiro al armar un pedido** es un movimiento `Retirar` más: la fase 5 le agrega el pedido.

### Fase 5. Pedidos de Tienda Nube

Pedidos pagados por preparar, con la ubicación de cada producto y el recorrido ordenado. Estados: por preparar, armando, armado, controlado y despachado. El embalador escanea cada producto; si no coincide, frena. Quien armó no puede controlar, salvo permiso especial. **Necesita:** credencial de Tienda Nube.

### Fase 6. Recepción y cuarentena

Ingreso de mercadería, etiqueta para lo que no tiene código, sugerencia de ubicación y estante de cuarentena para devoluciones, fallados o sin identificar.

### Fase 7. Conteos y rotación

Clasificación ABC, lista diaria de ubicaciones a contar, registro de diferencias e indicadores: errores por semana, pedidos por día y ubicaciones vacías.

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
