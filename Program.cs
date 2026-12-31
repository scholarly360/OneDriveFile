using System;
using System.Threading;

// Usage:   dotnet run -- "Documents/report.txt"
// The path is relative to your OneDrive folder.
if (args.Length != 1)
{
    Console.WriteLine("Usage: dotnet run -- \"Documents/report.txt\"");
    return;
}

var file = new OneDriveFile(args[0]);
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));

Console.WriteLine($"Location:  {file.FullPath}");
Console.WriteLine($"Pin state: {await file.GetPinStateAsync(timeout.Token)}");

try
{
    await file.PinAsync(timeout.Token);                       // download
    var tempPath = await file.CopyToTempAsync(timeout.Token); // copy
    Console.WriteLine($"Temp copy: {tempPath}");
}
finally
{
    await file.UnpinAsync(); // back to online-only if it started that way
}
