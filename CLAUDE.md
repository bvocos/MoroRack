# Instrucciones para Claude

- Respondé siempre en español rioplatense (con «vos»): respuestas, commits, PR, comentarios y documentación. Los nombres en el código también van en español.
- Antes de empezar una fase, leé `docs/plan.md`. Al terminarla, actualizá su estado y el README.
- Una fase por vez, en una rama desde `develop`, con la CI en verde. No adelantes funcionalidades de fases siguientes.
- Proyectos hermanos de referencia (mismo dueño, misma arquitectura): `bvocos/sportlink-gestion` (césped) y `bvocos/TiendaEmpire` (cliente de Dux, permisos). Reutilizá sus patrones antes de inventar otros.
- Cada módulo implementa `IModulo` y vive en `backend/src/Api/Features/{Nombre}`. Se enchufa en `CatalogoModulos`.
- El esquema de la base se cambia sólo con migraciones de EF Core.
- Dux y Tienda Nube se leen; no se escribe en ninguno de los dos sin una decisión explícita anotada en el plan.
- Única escritura autorizada en Dux (Bruno, 28/12/2026): ajustes de stock (`POST /v2/ingresos-egresos-stock`) aprobados por un Administrador, por la diferencia y nunca dos veces el mismo. Arranca en Simulación (no sale ningún POST); pasar a Prueba o Activo es sólo del Administrador y queda en la auditoría. Las pruebas y la CI usan siempre un Dux falso. En Tienda Nube se sigue sin escribir.
- Tokens y contraseñas nunca van al repositorio. Las pruebas usan servidores falsos de Dux y Tienda Nube.
- Los datos personales de los compradores se guardan al mínimo: lo necesario para preparar el pedido.

## Trabajo en equipo

- Nunca se sube directo a `develop` ni a `main`: cada cambio va en una rama y un PR chico, con la CI en verde.
- Antes de empezar, traé `develop` y mirá los PR abiertos.
- José lleva depósito, muebles, 3D, contenedores y etiquetas. Bruno lleva stock, pedidos, Tienda Nube, Dux y usuarios.
- Si una tarea cruza ese límite, avisá antes de hacerla.
