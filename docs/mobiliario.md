# Mobiliario del depósito

## Uso

En [Depósito](http://127.0.0.1:5175/deposito) elegí **Mobiliario**, seleccioná el tipo y ajustá el largo, la altura y la profundidad. El selector crea un elemento y no convierte el que ya está seleccionado. Guardá el plano para conservar los cambios. Los valores iniciales sirven de ejemplo. Las seis fotografías de Empire Padel orientaron la geometría y la paleta, sin usarse para estimar la escala exacta.

| Tipo | Representación y controles | Ubicaciones |
| --- | --- | --- |
| Rack metálico | Parantes metálicos, tablas, niveles y posiciones individuales | Una por nivel y posición |
| Mueble modular | Nichos blancos, filas, columnas y divisiones ajustables | Una por nicho |
| Mesa de despacho | Tapa lisa, tapizada o de madera, color y estantes inferior y superior opcionales | Ninguna, incluso con estante |
| Mueble para cajones | Módulo con frentes negros acanalados opcionales | Una por nicho, con o sin cajón visible |

En **Medidas individuales**, elegí una celda en la vista frontal o usá los selectores. El nivel 1 está abajo. El ancho útil general se refiere a un nivel completo. Las excepciones de nivel y posición se expresan en centímetros. El plano en planta muestra la fila elegida. Los datos se validan con las reglas de [racks modulares](racks-modulares.md). Un exceso genera un aviso y se contiene en el dibujo sin agrandar el mueble. La simulación de capacidad no registra existencias.

## Diagnóstico y arquitectura

El editor original creaba una estantería al agregar cualquier pieza de almacenamiento. La generación de códigos multiplicaba niveles por posiciones, la vista 2D dibujaba siempre la misma huella y el selector 3D dependía de las cajas de ubicación. Una mesa sin ubicaciones quedaba fuera del mecanismo de selección.

Se mantuvo la colección histórica estanterias y la clave de cada objeto. El contrato físico común reúne identificación, posición, giro, medidas exteriores y sector. El catálogo agrega una configuración tipada, la familia geométrica, valores iniciales, etiquetas y la capacidad de almacenamiento. Las opciones pertenecen a cada pieza. La copia de un elemento conserva medidas y excepciones sin compartir objetos editables.

El número de pasillo y el de elemento identifican también las mesas en el plano. Su identificador gráfico no se imprime como ubicación. La API exige cero filas y columnas para las mesas y vuelve a comprobar la capacidad de almacenamiento al generar las ubicaciones. Rechaza cambios de tipo sobre un identificador ya guardado. Esta decisión evita que una conversión involuntaria desactive ubicaciones. No se escriben productos ni stock.

### Archivos de interfaz

Rutas relativas a web/src/deposito salvo indicación en contrario.

| Archivo | Cambio | Responsabilidad |
| --- | --- | --- |
| mobiliario.ts | Nuevo | Unión discriminada, catálogo, fábrica, capacidades y copias |
| modelo.ts | Modificado | MuebleFisico, compatibilidad con Estanteria, filas y recuento de ubicaciones |
| SelectorMueble.vue | Nuevo | Menú de creación generado desde el catálogo |
| DimensionesFisicas.vue | Nuevo | Edición explícita de las tres medidas exteriores |
| OpcionesMueble.vue | Nuevo | Color de tapa, estante inferior y visibilidad de cajones |
| MedidasIndividuales.vue | Nuevo | Selector frontal por celda y excepciones de medida |
| ../views/DepositoView.vue | Modificado | Integración de componentes, historial, validación de entradas y guardado |
| MuebleSvg.vue y PlanoSvg.vue | Nuevo y modificado | Huella por familia y eventos comunes del plano |
| muebles3d.ts | Nuevo | Constructores de metal, nichos y mesa, detalles opcionales del cajón |
| escena.ts | Modificado | Niveles dibujados, celdas de búsqueda y geometría de ubicación |
| Vista3D.vue | Modificado | Instancias de Three.js, selección de piezas y localización por código |
| mobiliario.test.ts | Nuevo | Pruebas de tipos, copias, límites y ubicaciones |

Se reutilizaron modulosRack.ts, capacidad.ts, giro.ts, historial.ts, las operaciones de movimiento, el control de versiones y las advertencias de ubicaciones. Las piezas 3D comparten geometría de caja e instancias por grupo. No se agregaron bibliotecas, fotografías al repositorio, modelos descargados ni texturas.

### Archivos de API y persistencia

Rutas relativas a backend/src/Api.

- Features/Deposito/Mobiliario.cs es nuevo. Define el tipo, la validación de opciones y la serialización de la configuración.
- Features/Deposito/PlanoEndpoints.cs incorpora la configuración al contrato de lectura y escritura, valida las opciones aplicables y protege el tipo guardado.
- Features/Deposito/CodigosUbicacion.cs omite las piezas sin almacenamiento.
- Shared/Database/EntidadesDeposito.cs incorpora ConfiguracionMueble a la entidad histórica.
- Migrations/20261222211938_TiposMobiliario.cs y su Designer son nuevos. AppDbContextModelSnapshot.cs registra el modelo resultante.
- backend/tests/Api.Tests/DepositoTests.cs comprueba persistencia, compatibilidad, rechazo de configuraciones inválidas e identidad de ubicaciones.

La migración agrega una columna opcional citext a Estanterias. El JSON usa nombres de tipos estables. Un valor nulo identifica un rack anterior. No hay recreación de tablas, borrado de filas ni renumeración inicial. La migración se aplicó en PostgreSQL local. La API de 5315 sirve al editor de 5175. Usar la interfaz y API actualizadas en conjunto. Las versiones anteriores no interpretan el nuevo campo.

## Cómo agregar un tipo

1. Incorporar el discriminante a Configuracion y una ficha en catalogo. Definir si almacena, su familia visual y las medidas iniciales. El menú lee el catálogo.
2. Declarar el mismo valor en TipoMueble y definir sus reglas en Mobiliario.Valido y Almacena. Mantener los nombres persistidos. Si usa el mismo contrato JSON no necesita otra columna.
3. Agregar en OpcionesMueble solo los campos específicos. Reutilizar DimensionesFisicas y, si corresponde, MedidasIndividuales.
4. Reutilizar una familia de geometría cuando sea posible. Para una familia nueva registrar su constructor en muebles3d.ts, adaptar MuebleSvg y definir la geometría de las ubicaciones si las genera.
5. Probar duplicación, rotación, medidas extremas, persistencia y generación de ubicaciones. Verificar que editar el dibujo no cambie identificadores. Para tipos sin almacenamiento exigir cero ubicaciones también en la API.

## Acceso al mobiliario en racks metálicos

El acceso simple es el valor histórico. En Depósito seleccioná un rack y elegí **Doble acceso**. A es el frente original, sobre el eje Y local positivo. B es el reverso azul. El pasillo B empieza con el mismo número que A y se puede cambiar sin renumerar el rack. La referencia de las posiciones se mantiene de izquierda a derecha mirando desde A, incluso al girar el rack.

Cada posición se comparte por defecto. Hay una ubicación, una etiqueta y un saldo, accesibles por ambos lados. En 3D buscá su código y usá **Ver desde A** o **Ver desde B**. El color y las cajas del visor indican accesos y regiones ilustrativas. No miden existencias.

Para reservar profundidades, elegí nivel y espacio. **Todo el nivel** aplica la propuesta a cada posición, reemplazando asignaciones individuales de ese nivel. Ingresá ambas medidas en centímetros y pulsá **Aplicar asignación**. Revisá el resumen y guardá. Los valores escritos todavía sin aplicar son un borrador que se descarta al cambiar de selección.

| Fondo A | Fondo B | Libre en 120 cm | Resultado |
| --- | --- | --- | --- |
| Sin asignación | Sin asignación | Sin reserva | Una ubicación compartida con los 120 cm disponibles |
| 70 | 40 | 10 | Dos ubicaciones con 70 y 40 cm |
| 120 | 0 | 0 | Una ubicación exclusiva A |
| 0 | 120 | 0 | Una ubicación exclusiva B con el identificador original |

El fondo útil coincide con la profundidad exterior porque el modelo no registra pérdidas por estructura. La capacidad con fondo de caja suma las filas enteras que caben en cada reserva por separado. El espacio libre queda fuera del cálculo. Sin fondo de caja se considera una fila por posición física. No se deduce la ocupación real a partir del stock.

**Compartir desde ambas caras** devuelve la posición o el nivel seleccionado al modo compartido. **Acceso simple** retira las asignaciones del rack completo. Si desaparecen ubicaciones se usa la confirmación del editor y se bloquea la baja con saldo. Si una ubicación exclusiva conserva su código pero cambia directamente al lado opuesto con saldo, la API también bloquea el cambio. Al separar una compartida, todo su saldo sigue en la ubicación original A y la nueva B empieza vacía. El traslado se registra en Stock.

### Persistencia y códigos

La configuración opcional se guarda en ConfiguracionMueble como acceso con pasilloB y fondos por nivel y posición. Los racks históricos sin configuración siguen funcionando. El lector, las etiquetas y el índice de búsqueda 3D usan el código original P01-E01-N02-C03 para la ubicación principal y P01-E01-B02-C03 para la secundaria. En niveles de una posición se omite C. El prefijo identifica la estructura. El pasillo operativo B se muestra por separado.

La migración 20261223145525_CaraUbicacion añade Ubicaciones.CaraB con valor inicial falso y amplía la clave única de rack, nivel y posición. Solo la segunda ubicación independiente lleva ese indicador. Las zonas conservan su índice. El plan de ubicaciones reactiva los mismos identificadores al volver a separar. Se mantienen las mismas transacciones, auditoría y movimientos. Respaldá la base antes de actualizar. El índice anterior no admite dos registros de una misma posición, incluso inactivos. No reviertas la migración con ubicaciones B existentes.

### Archivos de doble acceso

- En web/src/deposito, AccesoMueble.vue y acceso.ts definen la edición y las regiones. mobiliario.ts, modelo.ts, capacidad.ts, perimetro.ts y redimension.ts integran configuración, recuentos, estimaciones y restricciones.
- MuebleSvg.vue, escena.ts, muebles3d.ts y Vista3D.vue representan el rack y sus accesos. etiquetas.ts, views/EtiquetasView.vue y views/DepositoView.vue muestran y filtran los códigos.
- En backend/src/Api, Features/Deposito/AccesoRack.cs, Mobiliario.cs, CodigosUbicacion.cs, PlanoEndpoints.cs y EtiquetasEndpoints.cs implementan el contrato, generación y validación. Features/Stock/StockEndpoints.cs añade la referencia operativa a la ficha existente.
- Shared/Database/EntidadesDeposito.cs y AppDbContext.cs incorporan la clave de cara. Migrations contiene 20261223145525_CaraUbicacion.cs, su diseñador y AppDbContextModelSnapshot.cs.
- Las pruebas específicas están en acceso.test.ts, etiquetas.test.ts, web/e2e/acceso.spec.ts y backend/tests/Api.Tests/StockTests.cs.

## Redimensionamiento en planta

Seleccioná un mueble en 2D. Los cuatro controles laterales cambian una dimensión y los de las esquinas cambian las dos. El punto naranja indica qué parte queda fija. Arrastrar desde el interior mueve la pieza. Escape cancela el gesto. Al soltar, el cambio se puede deshacer o rehacer en un paso. Usá Guardar para persistirlo.

En el panel, el selector de nueve posiciones usa los ejes propios del mueble. Si el extremo izquierdo local está contra una pared, elegí Central izquierda y editá Largo total. Para ampliar hacia el frente, fijá Superior central. El centro es la opción inicial al cambiar de selección. Los controles del plano toman el punto opuesto durante el gesto y conservan la elección numérica para la próxima edición.

El arrastre usa incrementos de un centímetro respecto del tamaño inicial, con contacto continuo en el límite y un máximo de 50 metros por eje. El campo numérico mantiene la precisión manual y rechaza medidas inválidas. El ajuste magnético se aplica al ampliar hacia una pared. Desactivarlo conserva las restricciones físicas.

La función prepararTamano en redimension.ts usa aPlano para transformar ambos sentidos del giro y calcula el nuevo centro a partir de la diferencia de dimensiones. En gestos mixtos se resuelve primero la reducción. Con el punto fijo, las huellas de una ampliación son anidadas y el primer contacto se obtiene por bisección. Se intenta completar cada eje libre por separado.

Se comparte la misma previsualización entre el SVG, las propiedades y la capacidad. El documento recibe solo los cambios de centro, largo y profundidad al confirmar. Los niveles, ajustes de espacios, códigos y asignaciones de stock se conservan. La vista 3D toma el documento confirmado. La API valida el perímetro y los cuatro ejes separadores de cada par candidato dentro del flujo habitual de guardado. No se requiere migración.

Las pruebas de geometría están en redimension.test.ts y las de historial, cancelación y stock en e2e/plano.spec.ts. Ejecutá npm test y npm run build desde web. La suite npm run test:e2e requiere PostgreSQL de prueba, OpenSSL y un navegador compatible con Playwright.

## Verificación y límites de la versión inicial

- Vitest superó 75 pruebas de 12 archivos. vue-tsc y Vite compilaron correctamente. No hay un script de lint de frontend configurado. Vite avisó sobre paquetes de más de 500 kB.
- .NET superó 91 pruebas en Debug y 91 en Release contra PostgreSQL 17 temporal. El build Release terminó sin errores ni advertencias. dotnet format verificó los archivos C# editados y EF confirmó que el modelo coincide con la migración.
- Chrome con Playwright usó la interfaz de 5175 y redirigió las solicitudes de API a la instancia temporal en 5316. Se crearon los cuatro tipos, se editó un nicho con decimales, se personalizó y giró la mesa, se duplicó, se eliminó la copia y se guardó y recargó el plano. Se verificaron los mismos 50 identificadores de ubicación después de quitar la mesa duplicada y cambiar la visibilidad de los cajones. También se probó seleccionar la mesa en 3D y arrastrarla en 2D. El ensayo no escribió el plano habitual.
- El modo uniforme y el mueble para cajones conservan su rejilla. La opción de mostrar cajones sigue siendo ilustrativa. El mueble modular admite también nichos personalizados.
- Los elementos comparten la numeración y los límites de pasillo de la entidad histórica. Si se incorporan muchas piezas operativas sin almacenamiento, convendrá separar su numeración de la de estanterías. Los frentes acanalados usan varias instancias por cajón y falta medir rendimiento con el máximo de ubicaciones. No se probó el flujo en dispositivos móviles físicos.

## Tramos de racks metálicos

Seleccioná **Personalizar por tramo** para partir del diseño actual. Indicá la cantidad y elegí un tramo por número o por su borde en la vista frontal. El borde naranja muestra el tramo seleccionado. Hacé clic en una bandeja para editar el nivel completo o en una celda para editar un espacio. El nivel 1 queda abajo. Las alturas en centímetros se acumulan desde la base. La profundidad y el exterior pertenecen al rack completo.

Los largos explícitos en metros se descuentan del largo exterior. Los tramos automáticos se reparten el resto. Si todos son fijos puede quedar largo libre. Las dimensiones incompatibles se señalan y se bloquea el guardado personalizado. Los espesores de dibujo no descuentan capacidad. Los controles globales son valores heredados. Restablecer un tramo recupera la distribución de base. Copiar y aplicar a todos incluyen las medidas y divisiones, manteniendo las asignaciones operativas de acceso en sus ubicaciones.

La propiedad opcional distribucion.tramos se serializa en DistribucionInterna. Cada elemento puede definir largoM, niveles, divisiones por nivel y ajustes. La ausencia de tramos conserva el modo uniforme. Para volver a uniforme se envía la distribución con tramos nulo. Los clientes deben reenviar la distribución al editar un rack personalizado. Se agregan y retiran tramos por el extremo final. No hay reordenamiento.

La clave de ubicación conserva el identificador del mueble, nivel, posición y cara. La posición interna es 100 por el índice de tramo desde cero más la posición local de 1 a 99. Los fondos usan la misma clave. El primer tramo conserva la nomenclatura anterior. Los siguientes agregan T02 a T99, por ejemplo P01-E01-T02-N01-C01. B sustituye a N si hay profundidad separada. Se mantiene el circuito de inventario, etiquetas, auditoría y reactivación. No se requiere migración. Comprobá el ancho de impresión para los códigos extendidos.

Para probar en un rack de ensayo de 6 m, configurá tres tramos con 3, 4 y 2 niveles. Indicá 1,8 m para el central y dejá automáticos los laterales. Deben medir 2,1 m cada uno. Dividí la bandeja inferior central en dos, asignale 60 cm de altura y verificá las vistas y la capacidad. Deshacé, rehacé, guardá y recargá. Una reducción que retire una ubicación ocupada debe exigir mover antes la mercadería.

## Transparencia automática en 3D

La barra de cámara incluye **Transparencia automática**, activada al abrir la vista. Funciona con General, Desde arriba y Por pasillo, independientemente de la visibilidad de las paredes. El mueble seleccionado conserva su aspecto salvo cuando la cámara entra en su volumen. El clic prioriza los objetos visibles detrás del mueble atenuado. Si solo hay piezas atenuadas, el clic recupera la primera. También se puede apagar la opción para seleccionarla.

La detección usa la envolvente orientada de cada mueble, descarta los candidatos alejados del segmento de visión y comprueba nueve rayos acotados al plano del objetivo. Un impacto central o dos periféricos inician la transición. La permanencia de 120 ms evita cambios rápidos al rozar un borde. El volumen es una aproximación que incluye las aberturas. La opción se limita a la sesión del visor y no viaja al servidor.

## Nichos irregulares del mueble modular

1. Seleccioná un modular y pulsá **Personalizar nichos**. El editor parte de las dimensiones útiles actuales. La geometría queda expresada en centímetros desde el borde izquierdo y la base. Las medidas exteriores siguen siendo independientes.
2. Elegí un nicho naranja en la vista frontal o por código. Los campos de posición y tamaño solo cambian esa abertura. Puede quedar espacio libre. Si la medida invade otra abertura se rechaza y se indica el motivo.
3. Para redistribuir espacio entre dos vecinos, seleccioná el vecino celeste y arrastrá la línea azul o indicá la coordenada exacta del divisor. Ambas aberturas deben compartir un lado completo.
4. **Dividir verticalmente** crea dos nichos lado a lado. **Dividir horizontalmente** crea dos nichos uno encima del otro. **Unir nichos** requiere que el resultado sea rectangular. Se mantienen los límites exteriores. Los divisores se dibujan únicamente donde hay bordes.
5. Cambiar medidas conserva la clave del nicho. Dividir o unir retira las claves involucradas y asigna códigos nuevos. Antes de guardar, mové el stock de las ubicaciones que se retiran y verificá las etiquetas. El editor permite deshacer y rehacer antes de guardar. **Volver a uniforme** recupera la distribución original con sus ajustes y aplica las mismas protecciones de inventario.
6. Guardá, recargá y buscá el código en 3D. El detalle de stock indica las coordenadas locales. La planta muestra un esquema frontal comprimido dentro de la huella única. Los nichos no suponen que haya cajones.

La lista opcional distribucion.nichos almacena nivel, posicion, x, z, ancho y alto en el JSON existente. Los dos primeros campos forman la clave operativa histórica. N21 a N99 se reservan para altas personalizadas con hasta 99 posiciones por serie. El contador ultimoNicho evita reutilizar claves retiradas. Estos números identifican aberturas y no representan su altura. Se admiten hasta 7821 altas personalizadas acumuladas por mueble. El modo uniforme conserva sus límites originales. No se migran muebles al cargar ni se generan tablas nuevas.

### Editor del plano

En Mobiliario → Guardar como plantilla se captura la pieza seleccionada. Mis plantillas permite editar sus datos o actualizar la configuración desde otra selección. El catálogo se guarda en el navegador. Insertar busca espacio libre y crea una copia independiente con contenedores vacíos y códigos nuevos. Guardá el plano para persistir lo insertado.

Quien tiene permiso de edición puede pasar a Consulta sin perder el borrador. La barra de creación y las propiedades se pliegan por separado. Guardar, deshacer y rehacer siguen accesibles al plegar la barra. Usá / para buscar por código y clic derecho para ver acciones. Ctrl, Cmd o Mayús + clic suma o quita muebles. En 2D, Mayús + arrastrar desde el fondo selecciona las piezas completamente encerradas. M mide entre dos puntos y Esc limpia la herramienta. B bloquea o desbloquea la pieza activa solo en este navegador.

En Organizar selección elegí eje, bordes o centros, distancia entre bordes y cantidad de copias. La distribución uniforme conserva los extremos. Las estaciones se desplazan como una unidad y las colisiones se validan por pieza. Un cambio grupal inválido se revierte completo, incluso en movimiento libre. Ctrl+Z y Ctrl+Y deshacen y rehacen la operación. Las copias reciben nuevos identificadores, sin contenedores removibles, stock ni historial. El imán de muebles es opcional y usa bordes proyectados y centros, con guías en planta.

**Estado de validación del editor.** Sin cambios de esquema ni de API. La cancelación de arrastre 2D descarta la previsualización sin registrar historial. Una baja rechazada conserva la selección. Los casos de regresión están en `edicion.spec.ts` y `contenedores.spec.ts`. Se verificaron 5 flujos en Chrome con base aislada y la compilación web. Queda sin probar la interrupción por segundo toque en dispositivo físico.

### Capacidad y ocupación

En Depósito → Ocupación, abrí el detalle por sector, mueble, tramo, nivel, nicho y contenedor. La huella y el volumen físico corresponden al exterior de los muebles de almacenamiento. La superficie útil suma bases de apoyo y el volumen útil suma los espacios efectivos. Una cara compartida cuenta una vez. Los contenedores reemplazan al nicho. Las ubicaciones fijas representan el volumen asignado, incluso si están vacías.

El saldo local determina qué ubicaciones están ocupadas. El volumen conocido suma unidades × volumen por variante. Si faltan dimensiones, no se publica un porcentaje completo ni se suma el remanente de esa ubicación al disponible. Los excedentes no compensan huecos vacíos. El disponible incluye reservas vacías y no garantiza encaje. Zonas y contenedores retirados quedan fuera del volumen. Los colores reflejan volumen por mueble en planta y por ubicación en 3D.

Medidas por producto usa cm y kg, requiere stock.configurar para guardar y persiste en MedidasArticulos, sin escribir en Dux. Usar en calculador permite giro horizontal y limita capas (una por defecto). No se comprueba resistencia por peso. El panel recalcula al editar y consulta saldos cada 30 segundos mientras está visible, al recuperar foco o a pedido.

### Estaciones de trabajo

En Estación de trabajo elegí otra pieza y usá Agrupar. Se pueden unir grupos ya armados. El arrastre, las flechas y X/Y trasladan el conjunto. Marcá Mover solo este mueble para ajustar una pieza. Giro, medidas y anclaje son individuales. Desagrupar conserva los muebles. El identificador de estación se guarda en el JSON del mobiliario. Las colisiones siguen usando cada huella y la edición libre permite superposiciones temporales.

En Mesa de despacho → Accesorios elegí tipo y apoyo. X/Y en metros parten del centro del tablero, hacia la derecha y el frente. El superior ocupa la mitad trasera, 60 cm sobre el tablero. Cada mesa admite hasta 64 accesorios gráficos, sin ubicaciones ni stock. El editor y la API validan apoyo, altura y cruces. El alto de la mesa sigue midiendo hasta el tablero. La transparencia incluye la altura del equipamiento.

### Contenedores removibles

En Depósito, seleccioná un mueble y abrí Contenedores. Indicá código de barras, dimensiones y desplazamientos desde la izquierda y la base (cm). Para apilar, ambas piezas deben admitirlo y una sola base debe sostener toda la huella. Aplicá y guardá el plano. Retirar deja la pieza sin nicho y disponible para reasignar o etiquetar.

Cada pieza comparte ID con su ubicación de stock. Cambiar el nicho actualiza el vínculo auditado sin transferir saldos. Un nicho con piezas no acepta stock suelto y la capacidad se calcula solo sobre ellas. Si ya tiene saldo, trasladalo primero a un contenedor retirado. Los cajones gráficos anteriores se conservan. Migración aditiva ContenedoresRemovibles.
