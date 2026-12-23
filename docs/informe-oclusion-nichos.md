# Depósito · Entrega local de visibilidad y nichos

## A. Transparencia automática

El visor ya usaba Three.js, OrbitControls, selección por rayos, instancias compartidas, movimiento libre, resaltados y visibilidad de paredes. Cambiar la opacidad del material compartido hubiera atenuado muebles ajenos al obstáculo.

Se incorporó una envolvente orientada por mueble, una prueba de distancia y nueve muestras de visión. La transición dura unos 210 ms y la salida espera 120 ms para evitar alternancias al rozar un borde. Dos pasadas instanciadas comparten transformaciones y colores. La opaca conserva la profundidad. La transparente tiene opacidad mínima de 0,13 y no escribe profundidad. Los lotes se liberan con la escena. Los clics y arrastres priorizan el primer objeto visible. Las preferencias se descartan al cerrar el visor. Sin migraciones ni llamadas de navegación al servidor.

Archivos en web/src/deposito: Vista3D.vue, oclusion.ts y oclusion.test.ts. También web/e2e/nichos.spec.ts y docs/mobiliario.md.

La suite aislada pasó 152 pruebas web y la compilación. La verificación final incluyó dos obstáculos, cámara interior, objetos detrás del objetivo, selección protegida, opacidad por instancia, recuperación, prioridad de clic e histéresis. Un caso con mil envolventes verificó que se actualizara únicamente el obstáculo y cesaran los cuadros al estabilizarse. Chrome probó los modos de cámara, la independencia de las paredes y la búsqueda sin ensuciar el documento.

La detección aproxima el mueble por su volumen exterior, por lo que puede atenuarlo al ver por una abertura. El orden de las superficies translúcidas dentro de un lote es aproximado. No se midieron FPS en distintas GPU ni se hizo una evaluación visual prolongada de parpadeos.

Para verificar manualmente, buscá un código en 3D, orbitá hasta interponer un rack y acercate hasta entrar en él. Seleccioná un objeto visible detrás. Alejate y comprobá la recuperación. Apagá la transparencia y probá Ocultar paredes, General, Desde arriba y Por pasillo.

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
