# Depósito · Informe de implementación local

## A. Colisiones

El motor SAT ya detectaba solapes al guardar y limitaba el cambio de tamaño. El movimiento solo barría el perímetro. Ahora cada mueble raíz agrega un obstáculo convexo al barrido. El contacto, la corrección parcial de una penetración histórica y el control de cambios comparten tolerancia con la API. El imán sigue usando paredes. No se alteró el modelo ni se ejecutaron migraciones.

Archivos del editor en web/src/deposito: huellas.ts, modelo.ts, perimetro.ts, movimiento.ts, redimension.ts y perimetro.test.ts. También web/src/views/DepositoView.vue, backend/src/Api/Features/Deposito/ColisionesMuebles.cs, backend/tests/Api.Tests/DepositoTests.cs y docs/perimetro.md.

La validación aislada pasó 148 pruebas web y 120 de API. Se agregaron después casos de filas giradas, giro inválido y corrección histórica en la API. Las pruebas finales se detallan abajo. La API evalúa el estado recibido. El barrido continuo corresponde a la traslación interactiva. El giro se valida en su orientación final. Todos los muebles se consideran apoyados en el piso.

[Procedimiento manual de colisiones](perimetro.md#superposiciones-antiguas)

## B. Tramos

El modelo uniforme ya tenía ajustes de nivel y celda y asignaciones de fondo. Se amplió el JSON de distribución, junto con el editor frontal, las vistas y la capacidad. Se conserva la clave del primer tramo y se reservan bloques de posiciones para los siguientes. Se reutilizan el historial del documento, la auditoría, la conciliación de ubicaciones y los bloqueos de inventario. Sin migración ni conversión masiva.

Archivos en web/src/deposito: modulosRack.ts, modelo.ts, acceso.ts, capacidad.ts, escena.ts, muebles3d.ts, etiquetas.ts, AccesoMueble.vue, MedidasIndividuales.vue, TramosRack.vue, MuebleSvg.vue, Vista3D.vue y tramos.test.ts. También web/src/views/DepositoView.vue y web/e2e/bays.spec.ts.

Archivos en backend/src/Api/Features/Deposito: DistribucionRack.cs, AccesoRack.cs, CodigosUbicacion.cs, PlanoEndpoints.cs y EtiquetasEndpoints.cs. También Features/Stock/StockEndpoints.cs, backend/tests/Api.Tests/StockTests.cs y docs/mobiliario.md.

Se admiten hasta 99 tramos, 20 niveles y 99 espacios por nivel, sujetos al máximo general de ubicaciones. La reducción se realiza desde el extremo final. Las profundidades asignadas deben liberarse antes de eliminar sus espacios. El material impreso requiere comprobar el formato para códigos extendidos.

[Procedimiento manual de tramos](mobiliario.md#tramos-de-racks-metálicos)

## Verificación final

Pasaron 150 pruebas Vitest, la comprobación de tipos, la compilación y 122 pruebas .NET con PostgreSQL temporal. Vite advirtió sobre el tamaño de paquetes. En Chrome pasaron 30 de 31 en la corrida inicial. Tras adaptar la prueba al diálogo de confirmación de etiquetas se repitieron tramos y doble acceso y pasaron ambos. Los ensayos de escritura usaron datos temporales. En 5175 se comprobó HTTP 200 en /deposito y /api/health. Antes y después del reinicio coincidió la huella de plano, muebles, ubicaciones y movimientos. Depósito Empire conservó versión 24, seis muebles y 175 ubicaciones activas. Sin publicación ni escrituras en Dux.
