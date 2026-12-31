using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

public sealed class OneDriveFile
{
    const FileAttributes Pinned = (FileAttributes)0x00080000;
    const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    const uint SfDataless = 0x40000000; // macOS "online-only" flag
    const string MacCli = "/Applications/OneDrive.app/Contents/MacOS/OneDrive";

    bool _restoreOnlineOnly;
    public string FullPath { get; }

    // 1) Get the file location
    public OneDriveFile(string relativePath)
    {
        FullPath = Roots().Select(root => Path.Combine(root, relativePath)).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Not found in a OneDrive folder", relativePath);
    }

    static IEnumerable<string> Roots()
    {
        if (OperatingSystem.IsWindows())
            return new[] { "OneDriveCommercial", "OneDriveConsumer", "OneDrive" }
                .Select(name => Environment.GetEnvironmentVariable(name))
                .OfType<string>();

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var cloud = Path.Combine(home, "Library", "CloudStorage");
            return Directory.Exists(cloud)
                ? Directory.GetDirectories(cloud, "OneDrive*")
                : Array.Empty<string>();
        }

        throw new PlatformNotSupportedException();
    }

    // 2) Discover whether it's pinned
    public async Task<string> GetPinStateAsync(CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows())
            return File.GetAttributes(FullPath).HasFlag(Pinned) ? "Pinned" : "Not pinned";

        return await RunAsync(MacCli, ct, "/getpin", FullPath);
    }

    public async Task<bool> IsOnlineOnlyAsync(CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows())
            return File.GetAttributes(FullPath).HasFlag(RecallOnDataAccess);

        var flags = await RunAsync("/usr/bin/stat", ct, "-f", "%Uf", FullPath);
        return (uint.Parse(flags) & SfDataless) != 0;
    }

    // 3) Pin with one call
    public async Task PinAsync(CancellationToken ct = default)
    {
        _restoreOnlineOnly |= await IsOnlineOnlyAsync(ct);

        if (OperatingSystem.IsWindows())
        {
            await RunAsync("attrib.exe", ct, "+p", "-u", FullPath);
            while (await IsOnlineOnlyAsync(ct))
                await Task.Delay(500, ct);
        }
        else
        {
            await RunAsync(MacCli, ct, "/pin", FullPath);
        }
    }

    // 4) Copy to temp and return the temp path
    public async Task<string> CopyToTempAsync(CancellationToken ct = default)
    {
        var folder = Directory.CreateTempSubdirectory("onedrive-").FullName;
        var target = Path.Combine(folder, Path.GetFileName(FullPath));

        await using var source = File.OpenRead(FullPath); // reading also downloads on macOS
        await using var destination = File.Create(target);
        await source.CopyToAsync(destination, ct);
        return target;
    }

    // 5) Unpin, only if it was online-only before PinAsync
    public async Task UnpinAsync(CancellationToken ct = default)
    {
        if (!_restoreOnlineOnly) return;

        if (OperatingSystem.IsWindows())
            await RunAsync("attrib.exe", ct, "-p", "+u", FullPath);
        else
            await RunAsync(MacCli, ct, "/unpin", FullPath);

        _restoreOnlineOnly = false;
    }

    static async Task<string> RunAsync(string exe, CancellationToken ct, params string[] args)
    {
        var info = new ProcessStartInfo(exe) { RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);

        using var process = Process.Start(info)!;
        var output = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return output.Trim();
    }
}
