# Depósito · Entrega local de visibilidad y nichos

## A. Transparencia automática

El visor ya usaba Three.js, OrbitControls, selección por rayos, instancias compartidas, movimiento libre, resaltados y visibilidad de paredes. Cambiar la opacidad del material compartido hubiera atenuado muebles ajenos al obstáculo.

Se incorporó una envolvente orientada por mueble, una prueba de distancia y nueve muestras de visión. La transición dura unos 210 ms y la salida espera 120 ms para evitar alternancias al rozar un borde. La pasada opaca conserva los índices originales para la selección. La transparente copia únicamente las instancias atenuadas en el orden original y reutiliza sus buffers. Sincroniza matrices y colores cuando cambia el conjunto o su versión. La opaca conserva la profundidad. La transparente tiene opacidad mínima de 0,13 y no escribe profundidad. Los lotes se liberan con la escena. Los clics y arrastres priorizan el primer objeto visible. Las preferencias se descartan al cerrar el visor. Sin migraciones ni llamadas de navegación al servidor.

Archivos en web/src/deposito: Vista3D.vue, oclusion.ts y oclusion.test.ts. También web/e2e/nichos.spec.ts y docs/mobiliario.md.

La suite aislada pasó 152 pruebas web y la compilación. La verificación final incluyó dos obstáculos, cámara interior, objetos detrás del objetivo, selección protegida, opacidad por instancia, recuperación, prioridad de clic e histéresis. Un caso con mil envolventes verificó que se actualizara únicamente el obstáculo y cesaran los cuadros al estabilizarse. Chrome probó los modos de cámara, la independencia de las paredes y la búsqueda sin ensuciar el documento.

La detección aproxima el mueble por su volumen exterior, por lo que puede atenuarlo al ver por una abertura. El orden de las superficies translúcidas dentro de un lote es aproximado. No se midieron FPS en distintas GPU ni se hizo una evaluación visual prolongada de parpadeos.

Para verificar manualmente, buscá un código en 3D, orbitá hasta interponer un rack y acercate hasta entrar en él. Seleccioná un objeto visible detrás. Alejate y comprobá la recuperación. Apagá la transparencia y probá Ocultar paredes, General, Desde arriba y Por pasillo.

### Fases 26.1 y 26.2 · Costo de las transparencias

Comparación contra `87e95ed` con Playwright, Chrome 159 sin interfaz, Intel i7-1255U e Iris Xe (ANGLE D3D11), visor de 1200 × 650 px y escala 1. Cámara a 3 m de altura, radio de 39 m, giro de 0,02 radianes por cuadro. Se descartaron 10 cuadros iniciales y se midieron 60 con transparencia automática. Cada rack tiene 4 niveles de 3 posiciones. La escena mixta alterna racks, modulares de 5 × 4 y mesas con estantes.

| Muebles | Triángulos/cuadro en racks | Triángulos/cuadro en mezcla | P95 racks (ms) | CPU racks (ms/dibujo) | CPU mezcla (ms/dibujo) |
|---:|---:|---:|---:|---:|---:|
| 10 | 4.538 → 2.875 | 6.435 → 3.991 | 17,2 → 17,0 | 0,49 → 0,43 | 0,79 → 0,95 |
| 50 | 26.450 → 16.242 | 39.362 → 24.187 | 17,0 → 16,9 | 0,41 → 0,51 | 0,46 → 0,54 |
| 100 | 52.850 → 33.569 | 77.402 → 48.716 | 17,1 → 17,5 | 0,44 → 0,63 | 0,40 → 0,58 |
| 250 | 132.050 → 75.743 | 193.802 → 110.258 | 16,9 → 17,2 | 0,43 → 0,67 | 0,50 → 0,63 |

Ambas versiones sostuvieron unos 60 FPS y entre 5 y 7 llamadas de dibujo. En reposo se registraron cero dibujos en 1,5 s. La compactación reduce los triángulos enviados a costa de CPU y buffers adicionales. Con el velo visible hay 7 geometrías y 7 materiales. Tras 60 cambios entre 10 y 250 racks, el heap JS después de GC fue de 5,31 MiB en la referencia con transparencia desactivada y 5,41 MiB con la optimización activa. Los 38 buffers WebGL del ensayo activo se liberaron al desmontar. El JS 3D comprimido pasó de 156,75 a 157,00 kB.

Son escenas sintéticas en una GPU. La CPU mide el envío del dibujo. Quedan sin medir el tiempo de GPU y la VRAM. De cuatro vistas mixtas estáticas, dos coincidieron píxel a píxel y dos variaron hasta 5/255 por canal. Sigue pendiente Safari en iPhone físico. La regresión `web/e2e/transparencias.spec.ts` verifica restauración y selección detrás de un rack en un borrador sin guardar.

### Fase 26.3 · Actualizaciones del visor

El visor conserva por mueble las ubicaciones, piezas y frentes. Si cambian sus medidas o su posición, actualiza los rangos de matrices y colores y la envolvente de oclusión, conservando la transición de opacidad. Si cambian los identificadores, el orden o el número de instancias, vuelve a crear los lotes de muebles. Los cambios de perímetro, sectores y zonas y la vista conjunta de plantas conservan el armado completo.

Comparación local con `c4707b6`, en las escenas mixtas y el equipo de la fase 26.2. Promedios de seis operaciones por columna, en ms desde el cambio reactivo hasta el envío del primer dibujo actualizado. La referencia incluye la espera programada de 60 ms. No se midieron latencia de red, presentación en pantalla ni tiempo de GPU.

| Muebles | Mover | Girar | Ancho | Alto | Seleccionar | Cambiar niveles | Heap JS tras GC (MiB) |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 10 | 105,8 → 2,3 | 91,8 → 1,8 | 91,6 → 2,0 | 93,9 → 1,4 | 1,5 → 4,1 | 102,7 → 8,6 | 4,29 → 3,98 |
| 50 | 118,8 → 1,8 | 118,7 → 1,5 | 117,9 → 4,2 | 114,4 → 2,3 | 4,1 → 1,4 | 118,2 → 14,9 | 5,12 → 4,64 |
| 100 | 119,2 → 2,1 | 114,1 → 1,7 | 115,6 → 1,7 | 116,1 → 2,3 | 2,3 → 1,3 | 117,8 → 16,6 | 5,89 → 5,21 |
| 250 | 159,7 → 2,7 | 152,2 → 2,5 | 163,1 → 2,7 | 152,9 → 5,3 | 6,2 → 1,2 | 144,2 → 24,9 | 7,36 → 6,74 |

Por tamaño, las 30 ediciones pasaron de 30 armados completos a cero. Los seis cambios de niveles renovaron los lotes de muebles. Seleccionar ya evitaba reconstrucciones y su tiempo varió en la escena chica. La navegación se mantuvo cerca de 60 FPS y se observaron cero dibujos durante 1,2 s en reposo. Son muestras locales breves.

`web/e2e/incremental3d.spec.ts` comprueba el desplazamiento, giro, deshacer y la matriz del vecino. Antes de integrar se contrastaron en memoria 12 operaciones desde dos ángulos con un armado completo, incluidas altas, bajas, reordenamiento y restauración de transparencia.

### Fase 26.4 · Apertura del visor

El visor reutiliza los colores asignados al construir la escena y conserva el foco inicial. El primer aviso de ResizeObserver ya no borra el canvas al repetir las medidas de montaje. Las dimensiones nuevas sí actualizan el visor. El módulo sigue cargándose al entrar a 3D.

Playwright alternó la referencia 5b3f126 y el cambio en el equipo de la fase 26.2, con 250 muebles por escena. Se midieron 160 aperturas, 20 por combinación de versión, escena y estado. En frío se inició un Chrome nuevo por muestra. En caliente se desmontó el visor y se volvió a abrir en la misma página con el módulo en caché y un contexto WebGL nuevo. Los módulos compilados se sirvieron en memoria, sin API ni tráfico externo.

| Escena | Mediana antes → después (ms) | P95 antes → después (ms) | Módulo (ms) | WebGL (ms) | Escena (ms) | Primer render (ms) |
|---|---:|---:|---:|---:|---:|---:|
| Racks, frío | 473 → 459 | 657 → 606 | 68,3 | 75,0 | 26,9 | 154,1 |
| Racks, caliente | 134 → 105 | 179 → 163 | 0,5 | 6,2 | 12,2 | 45,2 |
| Mixta, frío | 496 → 459 | 675 → 557 | 64,7 | 76,7 | 32,2 | 149,7 |
| Mixta, caliente | 135 → 116 | 168 → 140 | 0,6 | 6,8 | 16,3 | 50,9 |

Los totales estiman el primer cuadro visible desde la solicitud hasta el siguiente requestAnimationFrame sin reinicio del canvas. Las últimas cuatro columnas son medianas de etapas de la versión optimizada. No incluyen todo el montaje ni las esperas del navegador. El primer render incluye trabajo de shaders. En un ensayo separado, compileAsync tardó 91 ms en frío y 23 ms en caliente en la escena mixta. Se descartó la precompilación porque no mejoró de forma consistente la apertura. No se midieron tiempos internos de GPU ni presentación física en pantalla. El P95 corresponde al dato 19 de 20 ordenados por grupo.

La prueba web/e2e/dispositivos-inicio3d.spec.ts verifica carga diferida, reapertura sin reinicio redundante y redimensionamiento real. En una comparación adicional con selección inicial, los primeros cuadros de ambas versiones coincidieron en los cuatro escenarios.

### Fase 26.5 · Caché del motor 3D

Vite separa Three.js y OrbitControls en `motor3d`. El análisis de Rollup encontró una sola copia de Three.js y ningún ciclo estático en los 47 archivos JS. Sólo Vista3D importa el motor. Sus cinco puntos de entrada siguen siendo dinámicos. El límite de advertencia de Vite se mantiene y el motor supera 500 kB.

| Medición local del JS y CSS | 326eee0 | Motor separado |
|---|---:|---:|
| 2D, transferencia / solicitudes | 236.550 B / 16 | 236.581 B / 16 |
| Primera apertura 3D, gzip | 158.868 B | 159.319 B |
| Primera apertura 3D, transferencia / solicitudes | 159.468 B / 2 | 160.219 B / 3 |
| Reapertura 3D, transferencia / solicitudes | 0 B / 0 | 0 B / 0 |
| Apertura en frío, mediana / P95 | 269,9 / 334,1 ms | 236,7 / 312,4 ms |
| Reapertura, mediana / P95 | 134,4 / 162,4 ms | 132,8 / 161,8 ms |
| Ejecución JS, mediana en frío / caliente | 112,2 / 76,9 ms | 109,0 / 77,8 ms |

Playwright alternó compilaciones de producción en Chrome local con el plano de prueba, gzip y caché inmutable para recursos con hash. Dos tandas en orden inverso sumaron 50 contextos por versión, con una apertura y una reapertura por contexto. Frío significa primera carga del visor en ese contexto. Se midió desde el clic hasta el cuadro de animación posterior al primer dibujo instanciado. Resource Timing estima la transferencia con cabeceras y CDP ScriptDuration incluye la ejecución de la página. La red local y la GPU condicionan los tiempos.

La primera descarga suma 451 B gzip y una solicitud. El ahorro se da al cambiar el visor con el motor ya en caché. Con la separación aplicada a Vista3D de 5b3f126 y de 326eee0, ambos generaron `motor3d-fp6KjYx1.js` con idéntico SHA-256. En la segunda versión Chrome transfirió 0 B del motor (145.845 B gzip). El resultado depende de la caché HTTP, la versión de Three.js y los símbolos utilizados. La primera actualización desde el archivo monolítico requiere descargar el motor. Se mantuvieron las pruebas de recuperación ante cambios de versión del PR #37.

## B. Nichos irregulares

Ya existían medidas individuales, tramos de racks, editor frontal, anclas, colisiones, movimiento libre, códigos y conciliación de ubicaciones. Los tramos permiten alturas independientes entre columnas, pero un nicho también puede cruzar el límite de una columna. Para el modular se agregaron rectángulos locales opcionales al JSON de distribución. Se parte de las medidas útiles resueltas del modo uniforme. El mismo mueble conserva su huella y dimensiones exteriores. Los bordes coincidentes se consolidan al dibujar las divisiones. El espesor visual usa la referencia existente del modular.

El guardado reutiliza la auditoría y el control transaccional de saldos y etiquetas. Las ediciones dimensionales conservan las claves. Dividir o unir mediante el editor retira las claves afectadas y genera otras. La API valida medidas, límites, claves, solapes y bajas con stock. Para los nichos nuevos la serie numérica identifica la abertura y la descripción de stock informa las coordenadas. Sin migración, escritura en Dux ni gestión adicional de contenedores.

Archivos de web/src/deposito: EditorNichos.vue, MedidasIndividuales.vue, MuebleSvg.vue, Vista3D.vue, nichos.ts, nichos.test.ts, modelo.ts, modulosRack.ts, escena.ts, muebles3d.ts, capacidad.ts y etiquetas.ts. También web/src/views/DepositoView.vue y web/e2e/nichos.spec.ts.

Archivos del backend en backend/src/Api/Features/Deposito: DistribucionRack.cs, CodigosUbicacion.cs, PlanoEndpoints.cs y EtiquetasEndpoints.cs. También backend/src/Api/Features/Stock/StockEndpoints.cs y backend/tests/Api.Tests/StockTests.cs.

Las uniones y el desplazamiento compartido requieren dos lados completos coincidentes. Las divisiones iniciales son por mitades y luego se puede ajustar el divisor. Los huecos libres no crean ubicaciones. La vista de planta comprime el esquema frontal dentro de la huella. El modo personalizado fija las medidas en centímetros. Ampliar el exterior deja espacio libre y reducirlo demasiado bloquea el guardado. Se conservan las reglas de filas, anclaje y colisión a nivel del mueble. El código admite 7821 altas personalizadas acumuladas.

[Validación manual y contrato de datos](mobiliario.md#nichos-irregulares-del-mueble-modular). Probá también una división con saldo en una base de ensayo. El guardado debe impedir la baja hasta mover la mercadería.

## Verificación conjunta

Pasaron 156 pruebas de frontend, 123 de backend y la compilación con comprobación de tipos. Vite advirtió sobre el tamaño de algunos paquetes. La suite completa de Chrome pasó 33 casos. Después de ajustar las descripciones y el divisor numérico se repitieron tres casos de nichos y 3D, todos correctos. Los ensayos de guardado se hicieron sobre PostgreSQL temporal. Se comprobó conversión, edición, unión, división, rechazo de solapes, protección de stock, deshacer, rehacer, persistencia, búsqueda y recarga.

En 5175, /deposito y /api/health respondieron HTTP 200. La huella del plano, muebles, ubicaciones y movimientos antes y después de activar la API coincidió. Depósito Empire conserva versión 29, 7 muebles y 195 ubicaciones activas. Sin publicación ni push.
