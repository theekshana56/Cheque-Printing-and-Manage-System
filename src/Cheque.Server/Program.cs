using System.Text.Json;
using Cheque.Data.Remote;
using Cheque.Server;

// Cheque System Server: runs as a Windows service on the main PC ("Cheque System Server").
// For a test it can also be started by hand:  dotnet run --project src/Cheque.Server

var paths = ServerPaths.Default();

// Run by the installer: give the server its own Windows account and protect the shared folders, then stop
if (args.Contains("--prepare-service")) return ServiceSetup.Prepare(paths);

// Run every 5 minutes by the Windows task "Cheque System Updater": keeps the server running and up to date
if (args.Contains("--auto-update")) return await AutoUpdate.Run(paths);

ServerLog.Init(paths);

// Data from older versions becomes company files (once)
try { Cheque.Data.CompanyFiles.MigrateOldLayouts(paths.DataDir); }
catch (Exception ex) { ServerLog.Write("Could not turn the older data into company files yet: " + ex.Message); }

if (!paths.IsSetUp)
    ServerLog.Write("No company is shared yet. In the program, open a company and use Settings > Share this database.");

var port = RemoteProtocol.DefaultPort;
if (File.Exists(paths.PortFile) && int.TryParse(File.ReadAllText(paths.PortFile).Trim(), out var p) && p is > 1024 and < 65536)
    port = p;

var certificate = ServerCertificate.LoadOrCreate(paths.CertFile);
var code = PairingCode.From(certificate.RawData);

var app = ServerHost.Build(paths, port, certificate, args: args, asWindowsService: true);

// The program on this PC shows these to the Admin (Settings > Share this database)
var pin = ServerLink.PinOf(certificate.RawData);
var addresses = ServerCertificate.LocalAddresses().Select(a => a.ToString()).ToList();
File.WriteAllText(paths.InfoFile, JsonSerializer.Serialize(new { port, pairingCode = code, machine = Environment.MachineName, pin, addresses }));

// Next to each shared company file: the .nd file that tells other PCs where this server is (like QuickBooks)
foreach (var company in paths.Companies())
    Cheque.Data.NdFile.Write(company, new Cheque.Data.NdInfo(Environment.MachineName, addresses, port, pin, company.Id));

ServerLog.Write($"Cheque System Server started on {Environment.MachineName}, port {port}. Pairing code: {code}");
app.Run();
return 0;
