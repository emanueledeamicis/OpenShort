namespace OpenShort.Api;

// Tells that the application is up: the HEALTHCHECK of the image calls it through nginx, so it covers both.
// The database is not checked on purpose. The endpoint is public, and restarting the container would not bring
// back a MySQL server that is down. The application listens only after the migrations, so it does answer for them.
public static class HealthEndpoint
{
    public const string Path = "/api/health";

    public static void AddServices(IServiceCollection services) => services.AddHealthChecks();

    // Short circuit: no authentication, whose first request reads the JWT key from the database
    public static void Map(WebApplication app) => app.MapHealthChecks(Path).ShortCircuit();
}
