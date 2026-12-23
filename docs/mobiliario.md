# Mobiliario del depósito

## Uso

En [Depósito](http://127.0.0.1:5175/deposito) elegí **Mobiliario**, seleccioná el tipo y ajustá el largo, la altura y la profundidad. El selector crea un elemento y no convierte el que ya está seleccionado. Guardá el plano para conservar los cambios. Los valores iniciales sirven de ejemplo. Las seis fotografías de Empire Padel orientaron la geometría y la paleta, sin usarse para estimar la escala exacta.

| Tipo | Representación y controles | Ubicaciones |
| --- | --- | --- |
| Rack metálico | Parantes metálicos, tablas, niveles y posiciones individuales | Una por nivel y posición |
| Mueble modular | Nichos blancos, filas, columnas y divisiones ajustables | Una por nicho |
| Mesa de despacho | Tapa de color, línea central, bastidor, patas y estante inferior opcional | Ninguna, incluso con estante |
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

## Verificación y límites

- Vitest superó 75 pruebas de 12 archivos. vue-tsc y Vite compilaron correctamente. No hay un script de lint de frontend configurado. Vite avisó sobre paquetes de más de 500 kB.
- .NET superó 91 pruebas en Debug y 91 en Release contra PostgreSQL 17 temporal. El build Release terminó sin errores ni advertencias. dotnet format verificó los archivos C# editados y EF confirmó que el modelo coincide con la migración.
- Chrome con Playwright usó la interfaz de 5175 y redirigió las solicitudes de API a la instancia temporal en 5316. Se crearon los cuatro tipos, se editó un nicho con decimales, se personalizó y giró la mesa, se duplicó, se eliminó la copia y se guardó y recargó el plano. Se verificaron los mismos 50 identificadores de ubicación después de quitar la mesa duplicada y cambiar la visibilidad de los cajones. También se probó seleccionar la mesa en 3D y arrastrarla en 2D. El ensayo no escribió el plano habitual.
- El visor representa una rejilla de filas y columnas con medidas por celda. No fusiona nichos ni soporta todavía cantidades distintas de columnas por fila. Mostrar cajones opera por mueble. No equivale a inventario ni a ocupación real.
- Los elementos comparten la numeración y los límites de pasillo de la entidad histórica. Si se incorporan muchas piezas operativas sin almacenamiento, convendrá separar su numeración de la de estanterías. Los frentes acanalados usan varias instancias por cajón y falta medir rendimiento con el máximo de ubicaciones. No se probó el flujo en dispositivos móviles físicos.
