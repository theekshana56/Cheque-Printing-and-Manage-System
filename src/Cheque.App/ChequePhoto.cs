using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cheque.App;

// A photo of a cheque: made smaller and turned the right way up for reading and keeping
public static class ChequePhoto
{
    // As JPEG, the longest side at most maxSide pixels, turned by quarter turns
    public static byte[] Jpeg(string path, int maxSide, int quarterTurns)
    {
        var source = new BitmapImage();
        source.BeginInit();
        source.CacheOption = BitmapCacheOption.OnLoad;              // do not keep the file locked
        source.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        source.UriSource = new Uri(path);
        source.EndInit();
        source.Freeze();

        var group = new TransformGroup();
        var longest = Math.Max(source.PixelWidth, source.PixelHeight);
        if (longest > maxSide)
        {
            var s = (double)maxSide / longest;
            group.Children.Add(new ScaleTransform(s, s));
        }
        if (quarterTurns % 4 != 0) group.Children.Add(new RotateTransform(90 * (quarterTurns % 4)));

        BitmapSource image = group.Children.Count == 0 ? source : new TransformedBitmap(source, group);
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static BitmapSource Show(byte[] jpeg)
    {
        var image = new BitmapImage();
        using var stream = new MemoryStream(jpeg);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}

// Text recognition (OCR) built into Windows 10 and 11: offline, free, nothing leaves the PC. It is reached through
// Windows PowerShell, so the program needs no extra files. Good at printed numbers, weak at handwriting.
public static class ChequeOcr
{
    private const string Script = @"
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType = WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($op, [Type]$type) { $t = $asTask.MakeGenericMethod($type).Invoke($null, @($op)); $t.Wait(-1) | Out-Null; $t.Result }
$file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile])
$stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($engine -eq $null) { exit 3 }
$result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
foreach ($line in $result.Lines) { Write-Output $line.Text }
";

    // The text found on the picture (one line per printed line), or null when Windows could not read it
    public static async Task<string?> ReadTextAsync(byte[] jpeg)
    {
        var path = Path.Combine(Path.GetTempPath(), "cheque-ocr-" + Guid.NewGuid().ToString("N") + ".jpg");
        try
        {
            await File.WriteAllBytesAsync(path, jpeg);
            var script = "$ErrorActionPreference = 'Stop'\n[Console]::OutputEncoding = [Text.Encoding]::UTF8\n" +
                         "$path = '" + path.Replace("'", "''") + "'\n" + Script;
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var exe = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo(exe, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using var process = Process.Start(start);
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { /* already gone */ }
                return null;
            }
            var text = await output;
            return process.ExitCode == 0 ? text : null;
        }
        catch (Exception) { return null; }
        finally
        {
            try { File.Delete(path); } catch { /* a temporary file */ }
        }
    }
}
