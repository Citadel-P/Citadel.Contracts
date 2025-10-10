using Microsoft.AspNetCore.Builder;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Hosting.OpenApi;

public static class SwaggerUIOptionsExtension
{
    public static SwaggerUIOptions AddCustomSwaggerUIOptions(this SwaggerUIOptions options)
    {
        options.EnableDeepLinking();
        options.DisplayOperationId();
        options.DisplayRequestDuration();
        options.EnableTryItOutByDefault();
        options.EnablePersistAuthorization();
        options.InjectStylesheet("../swagger-ui/custom.css");

        return options;
    }
}
