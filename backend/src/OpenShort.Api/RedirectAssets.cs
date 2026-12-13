using Microsoft.Extensions.FileProviders;

namespace OpenShort.Api;

// The files that the pages of the redirect use, under /assets. The rest of wwwroot is not served:
// missing-link.html is the template that RedirectController fills in, and alone it would show its
// placeholders
public static class RedirectAssets
{
    public const string RequestPath = "/assets";

    public static void Use(WebApplication app)
    {
        var webRoot = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
        var folder = Path.Combine(webRoot, "assets");
        if (!Directory.Exists(folder))
        {
            return;
        }

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(folder),
            RequestPath = RequestPath
        });
    }
}
