using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Padm.Core.Models;
using Padm.Core.Services;

var root = Path.Combine(Path.GetTempPath(), "padm-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);

var bigFile = Path.Combine(root, "big.bin");
var pauseFile = Path.Combine(root, "pause.bin");
var downloadFolder = Path.Combine(root, "downloads");
Directory.CreateDirectory(downloadFolder);

byte[] bigBytes;
byte[] pauseBytes;

try
{
    Console.WriteLine("PADM download engine smoke test");
    Console.WriteLine("-------------------------------");

    bigBytes = RandomNumberGenerator.GetBytes(24 * 1024 * 1024);
    pauseBytes = RandomNumberGenerator.GetBytes(12 * 1024 * 1024);
    await File.WriteAllBytesAsync(bigFile, bigBytes);
    await File.WriteAllBytesAsync(pauseFile, pauseBytes);

    var port = GetFreePort();
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = Array.Empty<string>(),
        ContentRootPath = root
    });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls($"http://127.0.0.1:{port}");

    var app = builder.Build();
    app.MapGet("/big.bin", () => Results.File(bigFile, "application/octet-stream", "big.bin", enableRangeProcessing: true));
    app.MapGet("/pause.bin", () => Results.File(pauseFile, "application/octet-stream", "pause.bin", enableRangeProcessing: true));
    app.MapGet("/", () => "PADM smoke server");

    await app.StartAsync();
    Console.WriteLine($"Kestrel listening on http://127.0.0.1:{port}");

    var settings = new AppSettings
    {
        DownloadFolder = downloadFolder,
        MaxConcurrent = 2,
        DefaultThreads = 4
    };

    using var engine = new DownloadEngine(settings);
    var failures = new List<string>();

    engine.Failed += (_, item) => failures.Add($"{item.FileName}: {item.Error}");
    engine.StateChanged += (_, item) =>
    {
        if (item.Status is DownloadStatus.Completed or DownloadStatus.Failed)
        {
            Console.WriteLine($"  state: {item.Status} {item.FileName} {item.DownloadedBytes} bytes");
        }
    };

    var bigItem = new DownloadItem
    {
        Url = $"http://127.0.0.1:{port}/big.bin",
        Folder = downloadFolder,
        ThreadCount = 4,
        SortOrder = 1
    };

    var bigDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    engine.Completed += (_, item) =>
    {
        if (item.Id == bigItem.Id) bigDone.TrySetResult(true);
    };
    engine.Failed += (_, item) =>
    {
        if (item.Id == bigItem.Id) bigDone.TrySetResult(false);
    };

    var sw = System.Diagnostics.Stopwatch.StartNew();
    engine.Enqueue(bigItem);
    var bigOk = await bigDone.Task.WaitAsync(TimeSpan.FromSeconds(30));
    sw.Stop();

    if (!bigOk || bigItem.Status != DownloadStatus.Completed)
    {
        throw new InvalidOperationException($"Segmented download failed: {bigItem.Error}");
    }

    VerifyFile(bigItem.FilePath, bigBytes, "segmented download");
    Console.WriteLine($"  segmented download OK in {sw.ElapsedMilliseconds} ms with {bigItem.Segments.Count} segment(s)");

    var pauseItem = new DownloadItem
    {
        Url = $"http://127.0.0.1:{port}/pause.bin",
        Folder = downloadFolder,
        ThreadCount = 4,
        SpeedLimitBytesPerSec = 3 * 1024 * 1024,
        UseGlobalSpeedLimit = false,
        SortOrder = 2
    };

    var pauseDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    engine.Completed += (_, item) =>
    {
        if (item.Id == pauseItem.Id) pauseDone.TrySetResult(true);
    };
    engine.Failed += (_, item) =>
    {
        if (item.Id == pauseItem.Id) pauseDone.TrySetResult(false);
    };

    engine.Enqueue(pauseItem);
    await Task.Delay(700);
    engine.Pause(pauseItem);
    var bytesAtPause = pauseItem.DownloadedBytes;
    await Task.Delay(900);
    var bytesAfterWait = pauseItem.DownloadedBytes;

    if (pauseItem.Status != DownloadStatus.Paused)
    {
        throw new InvalidOperationException($"Pause did not settle, status is {pauseItem.Status}");
    }

    if (bytesAfterWait - bytesAtPause > 2 * 1024 * 1024)
    {
        throw new InvalidOperationException("Download kept growing after pause.");
    }

    Console.WriteLine($"  pause OK: {bytesAtPause} -> {bytesAfterWait} bytes while paused");

    engine.Resume(pauseItem);
    var pauseOk = await pauseDone.Task.WaitAsync(TimeSpan.FromSeconds(30));
    if (!pauseOk || pauseItem.Status != DownloadStatus.Completed)
    {
        throw new InvalidOperationException($"Resumed download failed: {pauseItem.Error}");
    }

    VerifyFile(pauseItem.FilePath, pauseBytes, "pause/resume download");
    Console.WriteLine("  pause/resume download OK");

    var blocker = new AdBlocker(settings);
    Console.WriteLine($"  ad blocklist hosts: {blocker.Count}");
    Assert(blocker.Count > 100, "blocklist should not be empty");
    Assert(blocker.ShouldBlock(new Uri("https://doubleclick.net/ad.js"), "https://gofile.io/d/abc"), "third-party ad should be blocked");
    Assert(blocker.ShouldBlock(new Uri("https://ads.gofile.io/ad.js"), "https://gofile.io/d/abc") == false, "first-party request should be allowed");
    Assert(blocker.ShouldBlock(new Uri("https://doubleclick.net/ad.js"), "https://gofile.io/d/abc", isDocument: true) == false, "documents should not be blocked");
    blocker.SetSiteEnabled("gofile.io", false);
    Assert(blocker.ShouldBlock(new Uri("https://doubleclick.net/ad.js"), "https://gofile.io/d/abc") == false, "disabled shields should allow ads");
    blocker.SetSiteEnabled("gofile.io", true);
    Assert(blocker.ShouldBlock(new Uri("https://doubleclick.net/ad.js"), "https://gofile.io/d/abc"), "re-enabled shields should block ads");
    Console.WriteLine("  ad blocker checks OK");

    if (failures.Count > 0)
    {
        throw new InvalidOperationException("Engine reported failures: " + string.Join(" | ", failures));
    }

    await app.StopAsync();
    Console.WriteLine();
    Console.WriteLine("ALL SMOKE TESTS PASSED");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine("SMOKE TEST FAILED: " + ex);
    return 1;
}
finally
{
    try
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
    catch
    {
        // ignored
    }
}

static int GetFreePort()
{
    var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
}

static void VerifyFile(string path, byte[] expected, string label)
{
    if (!File.Exists(path))
    {
        throw new InvalidOperationException($"{label}: output file is missing.");
    }

    var actual = File.ReadAllBytes(path);
    if (actual.Length != expected.Length)
    {
        throw new InvalidOperationException($"{label}: size mismatch {actual.Length} != {expected.Length}.");
    }

    var actualHash = SHA256.HashData(actual);
    var expectedHash = SHA256.HashData(expected);
    if (!actualHash.SequenceEqual(expectedHash))
    {
        throw new InvalidOperationException($"{label}: SHA-256 mismatch.");
    }
}

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException("Assertion failed: " + message);
    }
}
