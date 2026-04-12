using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Hosting.Middlewares;

internal sealed class HtmlIndexInterceptorMiddleware(RequestDelegate next, IWebHostEnvironment env)
{
    private string? _cachedHtml;
    private readonly Lock _lock = new();

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.Equals("/") && !context.Request.Path.Equals("/index.html"))
        {
            await next(context);
            return;
        }

        if (_cachedHtml == null)
        {
            lock (_lock)
            {
                if (_cachedHtml == null)
                {
                    var filePath = Path.Combine(env.WebRootPath, "index.html");
                    _cachedHtml = File.ReadAllText(filePath);
                }
            }
        }

        var nonce = context.Items["CSPNonce"] as string ?? string.Empty;
        var htmlWithNonce = _cachedHtml.Replace("__CSP_NONCE__", nonce, StringComparison.Ordinal);

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(htmlWithNonce);
    }
}