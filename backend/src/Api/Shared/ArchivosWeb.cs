using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace Api.Shared;

/// <summary>
/// La caché de la web. index.html se revisa siempre con el servidor: después de publicar, la próxima carga ya pide los
/// archivos nuevos. Los de /assets llevan un código en el nombre que cambia con su contenido, así que pueden guardarse un
/// año sin volver a pedirlos.
/// </summary>
public static class ArchivosWeb
{
    public const string SinCache = "no-cache";
    public const string ParaSiempre = "public, max-age=31536000, immutable";

    public static readonly StaticFileOptions Opciones = new()
    {
        OnPrepareResponse = c => c.Context.Response.Headers[HeaderNames.CacheControl] =
            c.Context.Request.Path.StartsWithSegments("/assets") ? ParaSiempre : SinCache,
    };
}
