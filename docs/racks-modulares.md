# Racks modulares en Depósito

Para crear racks, muebles de nichos, mesas de despacho y muebles para cajones desde el selector, consultá [Mobiliario del depósito](mobiliario.md).

## Cómo editar una estantería

En /deposito, elegí la estantería. En **Dimensiones físicas del rack** escribí el largo total, el alto total y la profundidad en metros. Solo los tres campos exteriores editan esas medidas. El valor inicial de largo para un rack nuevo sigue siendo 1,91 m.

En **Configuración interna** indicá los niveles, las posiciones por nivel y, opcionalmente, el largo por espacio en metros. El ancho útil en centímetros corresponde a todo un nivel. La altura útil es la que se asigna a cada nivel sin personalizar. Ambos aceptan decimales positivos con coma o punto. Las medidas exteriores conservan los máximos que valida la API.

En **Medidas individuales** elegí el nivel y luego el nivel completo o un espacio concreto. Cada medida individual reemplaza la medida heredada. Borrar una excepción devuelve ese campo al cálculo común. El nivel 1 corresponde al piso. El plano 2D muestra las divisiones del nivel que se está editando.

Al aumentar o reducir la cantidad de niveles o posiciones, las excepciones conservan su índice. Una excepción fuera del rango activo queda guardada pero no participa en el cálculo hasta que se vuelve a incluir esa posición. Los espacios sin medidas explícitas se reparten el espacio restante cuando no se fija un largo por espacio. El cálculo de capacidad suma las cajas que entran en cada posición, sin apilado.

Si aparece una incompatibilidad, corregí las medidas internas. Se permite guardar el borrador. La vista limita el dibujo al exterior y la calculadora no da una capacidad hasta resolver el aviso. La corrección visual no reescribe los valores.

## Decisiones y archivos

- web/src/views/DepositoView.vue separa los controles físicos e internos. Se eliminó la opción de mantener el largo por espacio y el manejador que reemplazaba el largo físico con el producto del paso y la cantidad. Cambiar niveles tampoco escribe el alto ni la profundidad.
- web/src/deposito/modelo.ts y modulosRack.ts guardan las excepciones por nivel y posición. La posición cero identifica una regla de nivel completo. Las copias de racks y las filas no comparten las excepciones editables. El cálculo de distribución no modifica la estantería.
- web/src/deposito/PlanoSvg.vue, escena.ts y capacidad.ts usan la distribución común. La escala física del contorno y la detección de colisiones siguen usando las dimensiones exteriores.
- backend/src/Api/Features/Deposito/DistribucionRack.cs valida posiciones, claves únicas y medidas positivas. PlanoEndpoints.cs lee y guarda la distribución por separado de las dimensiones exteriores. No se suman dependencias nuevas.
- backend/src/Api/Shared/Database/EntidadesDeposito.cs y backend/src/Api/Migrations/20261222205839_DistribucionInternaRack.cs, su Designer y AppDbContextModelSnapshot.cs agregan la columna opcional Estanterias.DistribucionInterna. El JSON registra el largo por espacio y las excepciones. Los racks anteriores mantienen sus datos y pueden seguir sin excepciones.
- web/src/deposito/modulosRack.test.ts, capacidad.test.ts, escena.test.ts y backend/tests/Api.Tests/DepositoTests.cs verifican geometría, límites, capacidad, persistencia e identidad de ubicaciones.

## Protección de ubicaciones

La API conserva las identidades por estantería, nivel y posición. Guardar un cambio que renumera o inactiva ubicaciones activas de un rack devuelve HTTP 409 y la lista de códigos afectados antes de confirmar. Cancelar deja intacta la versión de la base. Una baja confirmada conserva el registro inactivo. El modelo actual de Ubicacion no registra cantidades físicas de productos por posición. Se debe comprobar que estén libres antes de confirmar. No se escriben productos ni stock.

## Verificación local

- 90 pruebas de .NET en Release con PostgreSQL 17 temporal y TEST_SQL_CONNECTION. Compilación de la solución sin advertencias ni errores. EF Core confirmó que el modelo coincide con la migración. dotnet format con verificación de los archivos C# editados pasó.
- 66 pruebas de Vitest en 11 archivos. Pasaron vue-tsc y el build de Vite. No hay un script de lint de frontend en package.json. Vite mantiene un aviso por tamaño de algunos paquetes.
- Chrome con Playwright sobre http://127.0.0.1:5175/deposito, redirigiendo solo las solicitudes de API a una instancia de prueba con PostgreSQL temporal. Se creó un rack de 8,5 × 2 × 1,2 m, con cuatro niveles y tres espacios por nivel. Se personalizaron el nivel 2 y el espacio 3 con decimales. Se pasó a seis niveles y cinco espacios, con ancho útil de 820 cm y altura útil de 30 cm. El largo por espacio de 1,91 m produjo el aviso esperado y 1,5 m lo resolvió. Las dimensiones exteriores permanecieron idénticas. Se verificaron guardado, recarga, cinco divisiones en 2D, duplicación independiente, cancelación de reducción y apertura del lienzo 3D.
- En la instancia local habitual se aplicó la migración aditiva y se comprobó la conexión del puerto 5175 a la API actualizada en 5315. El ensayo de edición no utilizó el plano real.
