# Perímetro físico del depósito

## Uso

En Depósito, activá **Ajustar a paredes** para acercar el mueble a una pared o esquina durante el arrastre. El umbral inicial es de 12 cm y se configura en `AJUSTE_METROS` en `movimiento.ts`. La referencia indica pared o esquina y en 2D se resalta el segmento. Desactivar el imán u ocultar las paredes en 3D conserva la colisión. El giro se edita explícitamente. Las flechas usan desplazamientos sin imán.

En 3D arrastrá con el botón izquierdo sobre un mueble para moverlo, o sobre el fondo para girar la cámara. El control táctil de la cámara se conserva. En 2D también se puede arrastrar con el dedo en pantallas con edición habilitada.

El PDF suministra el contorno seleccionado. Para descontar patios interiores u otros huecos usá **Exclusiones**. Ingresá pares X e Y en metros, separados por punto y coma, con un vértice por línea. Por ejemplo, para excluir un cuadrado de 2 m de lado, ingresá

```
2;2
4;2
4;4
2;4
```

Dejá una línea vacía entre polígonos. No repitas el primer punto. Para quitar todos los huecos dejá el campo vacío y aplicá. Cada anillo admite de 3 a 100 vértices y todas las exclusiones juntas admiten 500. Deben quedar dentro del contorno, sin tocarse ni anidarse. Usá el contorno exterior para representar un entrante que llega a una pared.

## Implementación

- `perimetro.ts` construye los segmentos del rectángulo o polígono exterior y los huecos. Cada mueble usa su centro, largo, profundidad y rotación en grados en el plano XY, con Y hacia abajo. Las dimensiones útiles internas no cambian la huella. Un tipo nuevo con huella rectangular participa si está en la colección de estanterías.
- El centro debe pertenecer al piso y ningún segmento puede penetrar el interior de la huella. Se proyecta sobre la normal de cada segmento y los dos ejes del mueble. La tolerancia numérica es 1e-9 m. Se admite el contacto tangente. Esto cubre paredes cóncavas y huecos completamente encerrados.
- `movimiento.ts` calcula intervalos de entrada y salida para el recorrido completo. Avanza hasta el primer contacto y proyecta el desplazamiento restante sobre la tangente, hasta cinco contactos por evento. El imán solo elige proyecciones e intersecciones alcanzables. La búsqueda de espacio por intersección de rectas se reserva para crear una pieza cuando el centro visible es inválido.
- `DepositoView.vue` prepara las proyecciones una vez por gesto. Las vistas muestran una posición provisional y al soltar se registra una sola edición. En 3D se trasladan las instancias del mueble activo. Los avisos de superposición entre muebles siguen siendo informativos y se descartan pares por intervalos antes de comprobar los rectángulos.
- Las ediciones discretas, incluidas coordenadas escritas, giro e historial, validan el estado de destino. El barrido continuo corresponde al arrastre y las flechas. La API valida el estado completo de cada PUT con `Perimetro.cs` antes de persistir. Las coordenadas de los anillos se guardan al milímetro y el giro a centésimas de grado.
- La migración `20261222214057_ExclusionesPlano` agrega `Planos.Exclusiones` opcional. El contrato JSON usa `plano.exclusiones`, una lista de listas de puntos. Un valor nulo equivale a no tener huecos. Actualizá API y editor juntos. Un cliente anterior que omita este campo en un reemplazo completo puede borrar las exclusiones.
- Si hay muebles históricos fuera del piso, elegilos desde los avisos y usá **Corregir mueble fuera del plano** para editar varias medidas y coordenadas en una operación. Se bloquea el guardado hasta corregirlos. La migración no cambia muebles, ubicaciones ni inventario.

## Verificación

Ejecutá `npm test` y `npm run build` desde `web`. Para integración ejecutá `dotnet test MoroRack.sln -c Release` con `TEST_SQL_CONNECTION` apuntando a PostgreSQL descartable. En Chrome, con una planta de 10 × 5 m y un hueco desde (4,1) hasta (5,4), arrastrá un rack de 1,91 m desde (2,2.5) hacia la derecha. El centro debe detenerse en X = 3,045 m incluso con las paredes ocultas. Repetí con el imán apagado y verificá deshacer, rehacer y recarga.
