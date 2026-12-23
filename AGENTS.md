# MoroRack · Guía de trabajo

## Reglas permanentes

- Trabajá incrementalmente sobre la implementación existente. Aplicá Clean Code y SOLID, reutilizá componentes y evitá duplicaciones y refactorizaciones ajenas al pedido.
- Aprovechá el contexto disponible. Localizá símbolos con búsquedas acotadas como `rg -n 'símbolo' ruta`. Leé solo los fragmentos y archivos pertinentes. Evitá recorridos completos, relecturas sin motivo y salidas largas.
- Preservá datos, identificadores, códigos, ubicaciones, etiquetas, saldos e historial. Cambiá el esquema solo mediante migraciones EF Core versionadas y no destructivas.
- Mantené Dux en solo lectura. Usá servicios simulados y bases aisladas para pruebas. Protegé credenciales y datos personales.
- Probá primero el comportamiento modificado. Ampliá las pruebas si cambian contratos, persistencia o dependencias compartidas. Las órdenes están en [README, Pruebas](README.md#pruebas).
- Trabajá localmente. Cada push o despliegue requiere autorización expresa para esa entrega.
- Respondé en español rioplatense, con resultados breves, pruebas relevantes y pendientes concretos. Evitá informes repetidos.

## Mapa de consulta

- [README](README.md) resume arquitectura, ejecución y funcionalidades. [Plan](docs/plan.md) registra fases y decisiones. Consultá solo la sección necesaria. [CLAUDE.md](CLAUDE.md) conserva las convenciones del proyecto.
- API ASP.NET Core en `backend/src/Api/Features/<módulo>`. Cada módulo implementa `IModulo` y se registra en `Shared/Modulos/CatalogoModulos.cs`. Datos en `Shared/Database`, migraciones en `Migrations` y pruebas en `backend/tests/Api.Tests`.
- Vue en `web/src/views` y rutas en `web/src/router.ts`. Productos y Dux en `Productos`, inventario en `Stock`, pedidos y Tienda Nube en `Pedidos`. Pruebas unitarias junto al código y flujos de navegador en `web/e2e`.
- Depósito conecta `DepositoView.vue` con `web/src/deposito` y `Features/Deposito/PlanoEndpoints.cs`. Para geometría consultá [perímetro](docs/perimetro.md). Para configuración, códigos y límites consultá [mobiliario](docs/mobiliario.md).

## Estado relevante

- Integración `e11b20b` sobre fase 5. Incluye redimensionamiento con anclas, movimiento libre con validación al guardar, doble acceso, tramos, nichos irregulares y transparencia 3D. La distribución interna usa JSON y conserva una huella por mueble. Dividir o unir nichos exige resolver antes el stock afectado.
- Integración validada con 164 pruebas web, 152 de API y 17 de navegador seleccionadas. Quedaron pendientes la confirmación del despliegue en Railway y la medición de rendimiento 3D en distintas GPU.
- Al cerrar una tarea, actualizá solo la sección afectada si cambió una decisión, funcionalidad, prueba pendiente o limitación. Conservá una única referencia por tema y enlazala. Evitá acumular bitácoras.
