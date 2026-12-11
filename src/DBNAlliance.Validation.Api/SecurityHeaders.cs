namespace DBNAlliance.Validation.Api;

/// <summary>Standard security headers. The strict content security policy applies to the upload page only, so the Scalar reference keeps working.</summary>
internal static class SecurityHeaders
{
    public static Task Apply(HttpContext context, Func<Task> next)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers.XFrameOptions = "DENY";

        var path = context.Request.Path.Value ?? "/";
        if (path == "/" || path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            headers.ContentSecurityPolicy =
                "default-src 'self'; script-src 'self'; style-src 'self'; " +
                // The Optimus theme loads its logo, favicon and fonts from the main website.
                "img-src 'self' data: https://optimusways.com; font-src 'self' https://optimusways.com; " +
                "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        }

        return next();
    }
}
