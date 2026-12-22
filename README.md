# MoroRack

Sistema de depósito de Empire: dónde está cada producto, qué pedidos faltan preparar y cómo se mueve la mercadería. Lee los productos y el stock de Dux y los pedidos de Tienda Nube.

**Estado:** fase 0 (base del proyecto). Todavía no hay usuarios ni conexiones. El plan y los prompts están en [docs/plan.md](docs/plan.md).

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
dotnet run --project backend/src/Api
```

En otra terminal:

```powershell
cd web
npm install
npm run dev
```

Web: `http://localhost:5174`. API: `http://localhost:5314`. Los puertos son distintos a los de los otros proyectos para poder tenerlos abiertos a la vez.

## Pruebas

```powershell
docker compose up -d postgres-pruebas
$env:TEST_SQL_CONNECTION = "Host=localhost;Port=5435;Database=postgres;Username=postgres;Password=MoroRack_Test_2026"
dotnet test
cd web; npm test
```

## Producción

La conexión se toma de `ConnectionStrings__Default` o de `DATABASE_URL` (la que inyecta Railway). Las contraseñas de `docker-compose.yml` y de la CI son sólo para bases locales y descartables.
