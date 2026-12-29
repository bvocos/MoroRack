# MoroRack · Guía de trabajo

## Exploración mínima

- Reutilizá el contexto de la sesión. Localizá primero el archivo, componente, clase o función pertinente con `rg` o `git grep` dentro del módulo afectado.
- Empezá con un máximo orientativo de 5 archivos relevantes. Este límite no se aplica al buscar todos los usos de lo que vas a cambiar. En los demás casos, ampliá el alcance solo si una dependencia técnica lo exige.
- Leé solo los fragmentos necesarios. Evitá archivos completos si bastan fragmentos y no releas código sin cambios.
- No explores módulos ajenos ni hagas búsquedas recursivas globales por defecto. Las auditorías generales requieren autorización expresa.
- No cargues documentación completa, migraciones, dependencias, archivos generados, logs extensos ni archivos de bloqueo salvo necesidad concreta.

## Implementación y pruebas

- Aplicá el cambio mínimo de forma incremental con Clean Code y SOLID. Reutilizá componentes y funciones. Evitá duplicaciones y refactorizaciones no solicitadas.
- Revisá el diff generado y las dependencias afectadas.
- Usá Playwright para pruebas funcionales y E2E. Reutilizá la configuración y los fixtures existentes. No sustituyas Playwright por verificaciones manuales en Chrome.
- Conservá las pruebas unitarias y de integración existentes. Evitá refactorizaciones de pruebas fuera de alcance y dependencias redundantes.

## Cómo probar cada cambio

1. Antes de empezar, traé `develop`, mirá los PR abiertos y confirmá que la CI de `develop` esté en verde. Si está en rojo, avisá antes de seguir. Trabajá en una rama nueva.
2. Antes de cambiar una dirección de la API, un parámetro, una respuesta, un texto de pantalla, un permiso o una tabla, buscá con `git grep` todos los lugares que lo usan en `backend`, `web/src`, `web/e2e` y `backend/tests`. Actualizalos en el mismo cambio.
3. Si es un error, escribí primero una prueba que falle por ese motivo y después corregilo. Si es una función nueva, probá que ande, el error esperado, los permisos y el caso límite, en computadora y en celular si tiene pantalla.
4. Si agregás una separación de datos (planta, sector, usuario), probá con dos. Lo de una no se ve ni se modifica desde la otra. Revisá todas las consultas, no solo la principal.
5. Mientras programás, corré las [pruebas relacionadas](README.md#pruebas). Antes de abrir el PR, corré **todas** con el PostgreSQL de pruebas prendido.
   - En la raíz, `dotnet test`.
   - En `web`, `npm test`, `npm run build` y `npm run test:e2e`.
   - Si tocaste entidades, `dotnet ef migrations has-pending-model-changes --project backend/src/Api`.

   Si solo cambiaste documentación, alcanza con la CI.
6. Cada prueba prepara sus datos y deja todo como estaba, aunque falle. Tiene que pasar sola y en la tanda completa.
7. Si una prueba falla, buscá la causa. No la borres, no la saltees, no aflojes lo que comprueba ni le subas el tiempo para que pase. Si cambia a propósito lo que se espera, explicalo en el PR. Si la falla es ajena, demostralo corriendo la misma prueba en `develop`.
8. Si hay migración, probala también sobre una base de prueba con datos cargados. Las ubicaciones, el stock y los pedidos tienen que quedar iguales.
9. Después de traer `develop` y resolver conflictos, volvé a correr todo.
10. Nunca subas directo a `develop` ni a `main`. Con mi autorización, subí la rama y abrí un PR chico. Se une solo con `validar` y `pantallas` en verde.
11. No digas «listo» si algo no se corrió o falló. Cerrá siempre con qué cambiaste, cuántas pruebas pasaron y fallaron de cada tipo, qué no pudiste correr y por qué, y el estado de la CI.

Las pruebas usan siempre bases y datos de prueba aislados y servidores falsos. Nunca uses Railway, el Dux real ni la Tienda Nube real para probar.

## Seguridad e integridad

- Preservá datos, identificadores, códigos, ubicaciones, etiquetas, saldos e historial. Cambiá el esquema solo mediante migraciones EF Core versionadas y no destructivas.
- Mantené Dux en solo lectura, salvo los ajustes de stock aprobados por un Administrador (ver CLAUDE.md y docs/plan.md). Esta excepción nunca habilita servicios reales en pruebas. Protegé credenciales y datos personales.
- Trabajá localmente. Cada publicación de una rama y cada despliegue requieren autorización expresa para esa entrega. Respetá la regla 10.

## Respuesta

Respondé en español rioplatense. Informá únicamente cambios, resultados de pruebas, errores y pendientes, sin omitir fallos. El máximo de 10 líneas no se aplica al informe de pruebas ni cuando un problema requiere mayor explicación.

## Mapa de consulta

- [README](README.md) resume arquitectura, ejecución y funcionalidades. [Plan](docs/plan.md) registra fases y decisiones. Consultá solo la sección necesaria. [CLAUDE.md](CLAUDE.md) conserva las convenciones del proyecto.
- API ASP.NET Core en `backend/src/Api/Features/<módulo>`. Cada módulo implementa `IModulo` y se registra en `Shared/Modulos/CatalogoModulos.cs`. Datos en `Shared/Database`, migraciones en `Migrations` y pruebas en `backend/tests/Api.Tests`.
- Vue en `web/src/views` y rutas en `web/src/router.ts`. Productos y Dux en `Productos`, inventario en `Stock`, pedidos y Tienda Nube en `Pedidos`. Pruebas unitarias junto al código y flujos de navegador en `web/e2e`.
- Depósito conecta `DepositoView.vue` con `web/src/deposito` y `Features/Deposito/PlanoEndpoints.cs`. Para geometría consultá [perímetro](docs/perimetro.md). Para configuración, códigos y límites consultá [mobiliario](docs/mobiliario.md).

## Estado relevante

- Depósito admite [multiplanta por establecimiento](docs/plan.md#multiplanta-por-establecimiento). Conservá `plantaId` al leer y guardar. La selección se comparte entre 2D y 3D y se limpia al cambiar de planta.
- El editor admite anclajes, movimiento libre con validación al guardar, doble acceso, tramos, nichos, contenedores removibles y transparencia 3D. La distribución interna usa JSON y conserva una huella por mueble. Dividir o unir nichos exige resolver antes el stock afectado.
- Para pruebas que modifican el plano compartido, reutilizá `test` de `web/e2e/planoAislado.ts`. Requiere un solo worker y verifica la base descartable de la tanda antes de restaurar los datos. Sigue pendiente medir el rendimiento 3D en celulares reales con distintas GPU.
- Al cerrar una tarea, actualizá solo la sección afectada si cambió una decisión, funcionalidad, prueba pendiente o limitación. Conservá una única referencia por tema y enlazala. Evitá acumular bitácoras.
