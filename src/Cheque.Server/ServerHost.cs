using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace Cheque.Server;

// Builds the server. Used by the real service (Program.cs) and by the tests, which start one on this PC.
public static class ServerHost
{
    public static WebApplication Build(ServerPaths paths, int port, X509Certificate2 certificate,
                                       IPAddress? listenOn = null, string[]? args = null, bool asWindowsService = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args ?? Array.Empty<string>(),
            ContentRootPath = AppContext.BaseDirectory
        });
        if (asWindowsService) builder.Host.UseWindowsService(o => o.ServiceName = "ChequeSystemServer");
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 32 * 1024 * 1024;        // e-mails with a PDF attached go through here
            k.Listen(listenOn ?? IPAddress.Any, port, listen => listen.UseHttps(certificate));
        });

        var app = builder.Build();

        var tickets = new Tickets { Ending = t => ServerBackups.AfterSession(paths, t) };
        var sessions = new DbSessions(paths);
        new Api(paths, tickets, new LoginLimiter(), sessions).Map(app);

        // Every 30 seconds: sign out PCs that went quiet and close connections nobody uses any more
        var sweeper = new Timer(_ =>
        {
            try
            {
                foreach (var t in tickets.Sweep()) sessions.CloseAllFor(t.Id);
                sessions.Sweep();
            }
            catch (Exception ex) { ServerLog.Write("Sweep: " + ex.Message); }
        }, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        app.Lifetime.ApplicationStopping.Register(() => sweeper.Dispose());

        return app;
    }
}
