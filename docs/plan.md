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
- **Antes de publicar:** decidir si se cifran las claves de Data Protection que se guardan en PostgreSQL. Hoy la API avisa al arrancar que quedan sin cifrar.

### Fase 3. Plano, ubicaciones y 3D (próxima)

Subir el croquis, fijar la escala con una medida conocida, dibujar sectores y estanterías, generar los códigos `P-E-N` y ver el depósito en 3D (girar, acercar, tocar una ubicación). Etiquetas con código de barras en PDF. **Necesita:** el croquis con al menos una medida real.

### Fase 4. Stock por ubicación

Asignar ubicación fija por SKU; guardar, mover y retirar escaneando ubicación y producto. Buscar un producto y verlo resaltado en el 3D. Listas de «sin ubicar» y «sobrantes» contra Dux. **Necesita:** probar la pistola y saber qué productos tienen código de barras.

### Fase 5. Pedidos de Tienda Nube

Pedidos pagados por preparar, con la ubicación de cada producto y el recorrido ordenado. Estados: por preparar, armando, armado, controlado y despachado. El embalador escanea cada producto; si no coincide, frena. Quien armó no puede controlar, salvo permiso especial. **Necesita:** credencial de Tienda Nube.

### Fase 6. Recepción y cuarentena

Ingreso de mercadería, etiqueta para lo que no tiene código, sugerencia de ubicación y estante de cuarentena para devoluciones, fallados o sin identificar.

### Fase 7. Conteos y rotación

Clasificación ABC, lista diaria de ubicaciones a contar, registro de diferencias e indicadores: errores por semana, pedidos por día y ubicaciones vacías.

### Ideas para después

Ventas del local y de Mercado Libre, avisos de reposición, app instalable en el celular, impresora térmica de etiquetas, más de un depósito.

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
