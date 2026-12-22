# Prompt de puesta en marcha

Para pegar en Claude Code, abierto en la carpeta del proyecto (`C:\Users\Usuario\source\repos\MoroRack`).

```text
Poné en marcha MoroRack en esta PC (Windows, PowerShell) y verificá que funcione de punta a punta. Antes de empezar leé CLAUDE.md, README.md y docs/plan.md.

REGLAS
- No me pidas contraseñas ni el token de Dux por el chat, y no los escribas en archivos, comandos ni registros. Cuando haga falta uno, decime qué hacer y esperá a que te avise.
- Dux es sólo lectura. No escribas nada en Dux ni en Tienda Nube.
- No borres bases, volúmenes de Docker ni cambios locales sin preguntarme. No toques los otros proyectos ni sus contenedores.
- No empieces la fase 3 ni agregues funciones. Si encontrás un error, mostrame la causa y corregilo en una rama nueva desde develop, con una prueba.

1. CÓDIGO
   - Revisá git status. Si hay cambios sin guardar, frená y preguntame.
   - git fetch. Si el PR #2 (fase 2) ya está unido, usá develop actualizada. Si no, usá la rama fase-2-productos-dux.

2. REQUISITOS
   - Comprobá .NET SDK 9 (global.json), Node 22 o superior y Docker en ejecución. Si falta algo, decime qué instalar y esperá.
   - Comprobá que estén libres los puertos 5434 (base), 5435 (base de pruebas), 5314 (API) y 5174 (web). Si alguno está ocupado, decime por qué programa. No lo cierres.

3. PRUEBAS
   - docker compose up -d postgres postgres-pruebas
   - Con TEST_SQL_CONNECTION como dice el README, corré dotnet test. En web/, corré npm ci, npm test y npm run build. Tiene que pasar todo.

4. ADMINISTRADOR INICIAL
   - Pedime que corra yo, en otra terminal, este comando con una contraseña mía de 8 caracteres o más:
     dotnet user-secrets set "Admin:PasswordInicial" "MI_CONTRASEÑA" --project backend/src/Api
   - Esperá mi confirmación. No listes los user-secrets, porque muestra la contraseña.

5. ARRANQUE
   - Dejá corriendo en segundo plano la API (dotnet run --project backend/src/Api) y la web (npm run dev en web/).
   - Comprobá que http://localhost:5314/api/health responda ok, que las migraciones se hayan aplicado, que se haya creado «admin» y que http://localhost:5174 cargue.
   - Pedime que entre con «admin», cambie la contraseña y te avise.

6. DUX
   - Pedime que vaya a Dux en el menú, pegue el token, elija «Deposito empire» y guarde. La primera lectura arranca sola.
   - Seguila en el registro de la API y en la tabla SincronizacionesDux. Si falla, explicame el motivo antes de cambiar nada. La traducción del formato de Dux está toda en TraductorDux.cs.
   - Cuando termine, consultá la base (sólo SELECT) y decime: artículos leídos, cuántos tienen stock, cuántos con stock no tienen código de barras, cuántos tienen talle o color, cuántos tienen stock negativo y cuántos no traen dato de stock.
   - Dame 5 productos con su SKU y stock para que yo los compare con Dux. Incluí uno con talles.

7. PRUEBA DE USO
   - Pedime que busque un producto por nombre, por SKU y con la pistola, y que cree los usuarios de Pepe y Bruno (Administrador) y de Fabio (el perfil que corresponda).

8. CIERRE
   - Contame qué quedó andando, qué falló, cómo lo detengo y cómo lo vuelvo a arrancar. Si algún paso no se pudo comprobar, decilo.
```
