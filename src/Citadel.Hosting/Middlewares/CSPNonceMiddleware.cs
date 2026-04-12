using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;

namespace Hosting.Middlewares;

internal sealed class CspNonceMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        context.Items["CSPNonce"] = nonce;

        var isDev = context.RequestServices
            .GetRequiredService<IHostEnvironment>()
            .IsDevelopment();

        var csp = isDev
            ? "default-src 'self'; script-src 'self' 'unsafe-eval'; connect-src 'self' ws: wss:;"
            : $"default-src 'self'; " +
              $"script-src 'self' 'nonce-{nonce}'; " +
              "style-src 'self' 'unsafe-inline'; " +
              "img-src 'self' data:; " +
              "connect-src 'self' ws: wss:; " +
              "object-src 'none'; " +
              "frame-ancestors 'none'; " +
              "base-uri 'self';";

        context.Response.OnStarting(() =>
        {
            context.Response.Headers["Content-Security-Policy"] = csp;
            return Task.CompletedTask;
        });

        await next(context);
    }
}
