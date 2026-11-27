using System.Text.Json;
using Cheque.Data.Remote;
using Cheque.Server;

// Cheque System Server: runs as a Windows service on the main PC ("Cheque System Server").
// For a test it can also be started by hand:  dotnet run --project src/Cheque.Server

var paths = ServerPaths.Default();
ServerLog.Init(paths);

if (!paths.IsSetUp)
{
    ServerLog.Write("The Cheque System is not set up on this PC yet. Set it up in the program first, then start the server.");
    return 1;
}

var port = RemoteProtocol.DefaultPort;
if (File.Exists(paths.PortFile) && int.TryParse(File.ReadAllText(paths.PortFile).Trim(), out var p) && p is > 1024 and < 65536)
    port = p;

var certificate = ServerCertificate.LoadOrCreate(paths.CertFile);
var code = PairingCode.From(certificate.RawData);

var app = ServerHost.Build(paths, port, certificate, args: args, asWindowsService: true);

// The program on this PC shows these to the Admin (Settings > Share this database)
File.WriteAllText(paths.InfoFile, JsonSerializer.Serialize(new { port, pairingCode = code, machine = Environment.MachineName }));

ServerLog.Write($"Cheque System Server started on {Environment.MachineName}, port {port}. Pairing code: {code}");
app.Run();
return 0;
