# MoroRack · Guía de trabajo

## Exploración mínima

- Reutilizá el contexto de la sesión. Localizá primero el archivo, componente, clase o función pertinente con `rg` o `git grep` dentro del módulo afectado.
- Empezá con un máximo orientativo de 5 archivos relevantes. Ampliá el alcance progresivamente solo si una dependencia técnica real lo exige para completar la tarea.
- Leé solo los fragmentos necesarios. Evitá archivos completos si bastan fragmentos y no releas código sin cambios.
- No explores módulos ajenos ni hagas búsquedas recursivas globales por defecto. Las auditorías generales requieren autorización expresa.
- No cargues documentación completa, migraciones, dependencias, archivos generados, logs extensos ni archivos de bloqueo salvo necesidad concreta.

## Implementación y pruebas

- Aplicá el cambio mínimo de forma incremental con Clean Code y SOLID. Reutilizá componentes y funciones. Evitá duplicaciones y refactorizaciones no solicitadas.
- Revisá solo el diff generado y las dependencias afectadas. Ejecutá únicamente las [pruebas relacionadas](README.md#pruebas) sin repetir resultados aún válidos. Justificá cualquier ampliación por riesgo de regresión u otra necesidad concreta.
- Usá Playwright para pruebas funcionales y E2E. Reutilizá la configuración y los fixtures existentes. No sustituyas Playwright por verificaciones manuales en Chrome.
- Cubrí flujos exitosos, errores y casos límite. Validá escritorio y móvil cuando corresponda.
- Conservá las pruebas unitarias y de integración existentes. Evitá refactorizaciones de pruebas fuera de alcance y dependencias redundantes.

## Seguridad e integridad

- Preservá datos, identificadores, códigos, ubicaciones, etiquetas, saldos e historial. Cambiá el esquema solo mediante migraciones EF Core versionadas y no destructivas.
- Mantené Dux en solo lectura, salvo los ajustes de stock aprobados por un Administrador (ver CLAUDE.md y docs/plan.md). Usá servicios simulados, bases y datos de prueba aislados. Protegé credenciales y datos personales.
- Trabajá localmente. Cada push o despliegue requiere autorización expresa para esa entrega.

## Respuesta

Respondé en español rioplatense. Informá únicamente cambios, resultados de pruebas, errores y pendientes, sin omitir fallos. Usá un máximo de 10 líneas, salvo que un problema requiera mayor explicación.

## Mapa de consulta

- [README](README.md) resume arquitectura, ejecución y funcionalidades. [Plan](docs/plan.md) registra fases y decisiones. Consultá solo la sección necesaria. [CLAUDE.md](CLAUDE.md) conserva las convenciones del proyecto.
- API ASP.NET Core en `backend/src/Api/Features/<módulo>`. Cada módulo implementa `IModulo` y se registra en `Shared/Modulos/CatalogoModulos.cs`. Datos en `Shared/Database`, migraciones en `Migrations` y pruebas en `backend/tests/Api.Tests`.
- Vue en `web/src/views` y rutas en `web/src/router.ts`. Productos y Dux en `Productos`, inventario en `Stock`, pedidos y Tienda Nube en `Pedidos`. Pruebas unitarias junto al código y flujos de navegador en `web/e2e`.
- Depósito conecta `DepositoView.vue` con `web/src/deposito` y `Features/Deposito/PlanoEndpoints.cs`. Para geometría consultá [perímetro](docs/perimetro.md). Para configuración, códigos y límites consultá [mobiliario](docs/mobiliario.md).

## Estado relevante

- Integración `e11b20b` sobre fase 5. Incluye redimensionamiento con anclas, movimiento libre con validación al guardar, doble acceso, tramos, nichos irregulares y transparencia 3D. La distribución interna usa JSON y conserva una huella por mueble. Dividir o unir nichos exige resolver antes el stock afectado.
- Integración validada con 164 pruebas web, 152 de API y 17 de navegador seleccionadas. Quedaron pendientes la confirmación del despliegue en Railway y la medición de rendimiento 3D en distintas GPU.
- Al cerrar una tarea, actualizá solo la sección afectada si cambió una decisión, funcionalidad, prueba pendiente o limitación. Conservá una única referencia por tema y enlazala. Evitá acumular bitácoras.
