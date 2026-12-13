using System;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.HomeAlgorithm.Injection;

/// <summary>
/// Puts a tiny middleware in front of Jellyfin's pipeline that serves index.html with our script added.
/// Nothing on disk changes, and it survives Jellyfin upgrades.
/// </summary>
public class IndexInjectionStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            var injector = app.ApplicationServices.GetRequiredService<IndexHtmlInjector>();
            app.Use((context, nextMiddleware) => ServeIndex(context, nextMiddleware, injector));
            next(app);
        };
    }

    private static async Task ServeIndex(HttpContext context, Func<Task> next, IndexHtmlInjector injector)
    {
        var request = context.Request;
        if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && Plugin.Instance?.Configuration.InjectClientScript == true
            && IsIndexPath(request.Path.Value))
        {
            var html = injector.GetInjectedIndex();
            if (html is not null)
            {
                var bytes = Encoding.UTF8.GetBytes(html);
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.Headers.CacheControl = "no-cache";
                context.Response.ContentLength = bytes.Length;
                if (HttpMethods.IsGet(request.Method))
                {
                    await context.Response.Body.WriteAsync(bytes).ConfigureAwait(false);
                }

                return;
            }
        }

        await next().ConfigureAwait(false);
    }

    /// <summary>Matches "{baseUrl}/web/" and "{baseUrl}/web/index.html".</summary>
    public static bool IsIndexPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase);
    }
}
