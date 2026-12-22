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

- **La conexión con Dux está en TiendaEmpire**, no en el sistema de césped. Son el cliente de la API v2 (límite de pedidos, reintentos, paginado) y el traductor de ítems, con talle y color. Es de sólo lectura. Según `docs/conexion-dux.md` de ese repositorio, se probó contra un Dux simulado y falta verificarla con el token real: hay que confirmarlo en la fase 2.
- **El catálogo es más grande que lo que dice la auditoría:** la auditoría habla de más de 150 SKU; Tienda Nube tiene 4.516 productos (22/12/2026), muchos sin stock. Conviene trabajar sólo con lo que tiene stock en Dux.
- **Tienda Nube ya da lo necesario por pedido:** número, estado de pago y de preparación, SKU, cantidad y forma de envío. El sistema va a necesitar **su propia credencial**: la conexión que usa Claude no sirve para una aplicación publicada.
- **El SKU une todo, pero no alcanza con talles y colores:** en Dux, el talle y el color son detalles de un mismo código. Hay que emparejar SKU más talle y color, o código de barras.

## Fases

Cada fase termina publicada en `develop` y probada antes de pasar a la siguiente.

### Fase 0. Base del proyecto (hecha)

API, web, base, pruebas, CI, Docker y registro de módulos.

### Fase 1. Usuarios y permisos (próxima)

Perfiles de partida, editables: Administrador, Encargado, Recepción, Armador, Embalador y Consulta.

**Prompt:**

> Leé `CLAUDE.md` y `docs/plan.md` y hacé la fase 1 en una rama desde `develop`.
>
> 1. Tomá de TiendaEmpire el patrón de `Features/Auth` (cookie de sesión, matriz de permisos por módulo y acción, cambio de contraseña obligatorio, límite de intentos, sesión que se cierra si cambian los permisos) y las claves de Data Protection en PostgreSQL. Adaptalo como `ModuloUsuarios`.
> 2. Que cada `IModulo` declare sus permisos y el catálogo se arme solo. Todo endpoint exige sesión, salvo `/api/health` y el login.
> 3. Perfiles iniciales: Administrador, Encargado, Recepción, Armador, Embalador y Consulta. El perfil es una plantilla: al asignarlo se copian los permisos y se pueden ajustar por usuario.
> 4. Auditoría de cambios: usuario, fecha, qué cambió y valores anterior y nuevo, sin contraseñas.
> 5. Primera migración, aplicada al arrancar. El usuario inicial se crea con una contraseña tomada de una variable de entorno (`Admin__PasswordInicial`), nunca una fija en el código.
> 6. Web: login, menú según permisos, ABM de usuarios y pantalla de auditoría. Tiene que usarse bien en celular.
> 7. Pruebas de integración: sin sesión da 401, sin permiso da 403, un usuario desactivado pierde el acceso y no se puede quitar al último administrador.
>
> Al terminar, mostrame qué quedó, qué probaste y qué decisión necesitás de mí. No avances a la fase 2.

### Fase 2. Productos desde Dux

Traer SKU, nombre, talle, color, códigos de barra y stock del depósito elegido. Token cifrado y cargado por un administrador. Diagnóstico con datos reales antes de activar la sincronización. Listado con búsqueda por nombre, SKU o código escaneado. **Necesita:** token de Dux y qué depósito de Dux corresponde.

### Fase 3. Plano, ubicaciones y 3D

Subir el croquis, fijar la escala con una medida conocida, dibujar sectores y estanterías, generar los códigos `P-E-N` y ver el depósito en 3D (girar, acercar, tocar una ubicación). Etiquetas con código de barras en PDF. **Necesita:** el croquis con al menos una medida real.

### Fase 4. Stock por ubicación

Asignar ubicación fija por SKU; guardar, mover y retirar escaneando ubicación y producto. Buscar un producto y verlo resaltado en el 3D. Listas de «sin ubicar» y «sobrantes» contra Dux. **Necesita:** saber qué pistola se usa y qué productos tienen código de barras.

### Fase 5. Pedidos de Tienda Nube

Pedidos pagados por preparar, con la ubicación de cada producto y el recorrido ordenado. Estados: por preparar, armando, armado, controlado y despachado. El embalador escanea cada producto; si no coincide, frena. Quien armó no puede controlar, salvo permiso especial. **Necesita:** credencial de Tienda Nube y saber cuándo Dux descuenta esas ventas.

### Fase 6. Recepción y cuarentena

Ingreso de mercadería, etiqueta para lo que no tiene código, sugerencia de ubicación y estante de cuarentena para devoluciones, fallados o sin identificar.

### Fase 7. Conteos y rotación

Clasificación ABC, lista diaria de ubicaciones a contar, registro de diferencias e indicadores: errores por semana, pedidos por día y ubicaciones vacías.

### Ideas para después

Ventas del local y de Mercado Libre, avisos de reposición, app instalable en el celular, impresora térmica de etiquetas, más de un depósito.

## Preguntas abiertas

1. **Depósitos:** ¿es uno solo? ¿Qué nombre tiene en Dux?
2. **Croquis:** ¿hay un plano o dibujo con medidas?
3. **Pistola:** ¿ya hay lectora? ¿Van a usar computadora, tablet o celular en el depósito?
4. **Tienda Nube y Dux:** cuando entra una venta web, ¿Dux la descuenta sola? ¿En qué momento?
5. **Locales:** ¿la mercadería del salón sale del mismo stock que la del depósito?
6. **Personas:** además de Pepe y Fabio, ¿quiénes lo van a usar y para qué?
