# MoroRack

Sistema de depósito de Empire: dónde está cada producto, qué pedidos faltan preparar y cómo se mueve la mercadería. Lee los productos y el stock de Dux y los pedidos de Tienda Nube.

**Estado:** fase 2 (usuarios, permisos, auditoría y productos desde Dux). Todavía no está conectado a Tienda Nube. Para instalarlo paso a paso con Claude Code: [docs/puesta-en-marcha.md](docs/puesta-en-marcha.md). El plan y los prompts están en [docs/plan.md](docs/plan.md).

## Arquitectura

La misma que el sistema de césped y TiendaEmpire:

- **API:** ASP.NET Core 9 organizada por funcionalidad (`backend/src/Api/Features/*`).
- **Base:** PostgreSQL 17 con EF Core.
- **Web:** Vue 3, TypeScript y PrimeVue (`web/`).
- **Publicación:** un contenedor en Railway (API y web juntas), con validación previa en GitHub Actions.

Cada funcionalidad es un módulo que implementa `IModulo` (ficha, servicios y endpoints) y se agrega en `Shared/Modulos/CatalogoModulos.cs`. Sumar una nueva no obliga a tocar las demás.

## Ejecutar

Requisitos: .NET SDK 9, Node 22 y Docker (o un PostgreSQL propio).

```powershell
docker compose up -d postgres
dotnet user-secrets set "Admin:PasswordInicial" "UNA_CONTRASEÑA_TUYA" --project backend/src/Api
dotnet run --project backend/src/Api
```

La API crea las tablas y, si no hay usuarios, el usuario `admin` con esa contraseña (8 caracteres o más). Al entrar te pide reemplazarla. El `user-secrets` se hace una sola vez y no queda en el repositorio.

En otra terminal:

```powershell
cd web
npm install
npm run dev
```

Web: `http://localhost:5174`. API: `http://localhost:5314`. Los puertos son distintos a los de los otros proyectos para poder tenerlos abiertos a la vez.

## Usuarios y permisos

- **Perfiles:** Administrador, Encargado, Recepción, Armador, Embalador y Consulta (`Shared/Permisos/Perfiles.cs`).
- **Cada módulo declara sus permisos** y qué perfiles los traen (`IModulo.Permisos`). Al instalar uno, los usuarios existentes reciben solos los que le tocan a su perfil.
- **Ajustes por persona:** se guardan sólo las diferencias con el perfil. Se aplican en el momento, sin volver a entrar.
- **Sólo un Administrador maneja usuarios.** Siempre queda al menos uno activo y nadie puede quitarse ese acceso a sí mismo.
- **Los usuarios no se borran, se desactivan:** así el historial siempre dice quién fue.
- **Ingreso:** 5 intentos fallidos bloquean la cuenta 15 minutos. Un administrador la destraba asignando otra contraseña provisoria.
- **Auditoría:** todo cambio en una `Entidad` hecho con sesión queda registrado, sin contraseñas.

En un endpoint nuevo: `.RequerirPermiso("modulo.accion")`. Todo pide sesión, salvo lo marcado con `AllowAnonymous`.

## Productos desde Dux

- **Sólo lectura.** Se leen los ítems habilitados y su stock disponible en el depósito elegido. No se leen precios.
- **Un artículo es lo que se guarda en un estante:** un ítem de Dux o, si tiene talles o colores, cada uno de ellos. Se identifica por `cod_item` más `id_det_item`.
- **Se conecta desde el panel** (Dux, sólo Administrador): se pega el token, se prueba contra Dux y se guarda cifrado; después se elige el depósito. No se lee de variables de entorno ni de `appsettings`.
- **Todo o nada:** si falla una página de Dux, no cambia nada. Si vinieran menos de la mitad de los artículos que había, tampoco: hay que aceptarlo a mano.
- **Lo que deja de venir queda inactivo, nunca se borra:** ubicaciones y movimientos lo van a referenciar.
- **Se actualiza solo** cada 10 minutos (configurable), de a una lectura por vez aunque haya varias instancias.
- **La pistola:** en Productos, el campo de búsqueda queda enfocado. Un código exacto muestra sólo ese producto, aunque no tenga stock, y la lectura siguiente reemplaza a la anterior.

`DuxCliente` y `TraductorDux` vienen de TiendaEmpire. Si Dux cambia su formato, se corrige en `TraductorDux` y conviene llevar el arreglo a los dos proyectos.

## Migraciones

```powershell
dotnet tool restore
dotnet ef migrations add NombreDelCambio --project backend/src/Api --output-dir Migrations
```

Se aplican al arrancar la API. La CI falla si el modelo cambió y falta la migración.

## Pruebas

```powershell
docker compose up -d postgres-pruebas
$env:TEST_SQL_CONNECTION = "Host=localhost;Port=5435;Database=postgres;Username=postgres;Password=MoroRack_Test_2026"
dotnet test
cd web; npm test
```

## Producción

Antes del primer arranque hay que definir `Admin__PasswordInicial`. Sin esa variable no se crea ningún usuario y el registro de la API lo avisa.

La conexión se toma de `ConnectionStrings__Default` o de `DATABASE_URL` (la que inyecta Railway). Las contraseñas de `docker-compose.yml` y de la CI son sólo para bases locales y descartables.
