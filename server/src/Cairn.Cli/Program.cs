using Cairn.Cli;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
var environment = new[] { "CAIRN_SERVER", "CAIRN_TOKEN", "CAIRN_CONFIG" }.Where(n => Environment.GetEnvironmentVariable(n) != null).ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n)!);
try { return await Commands.RunAsync(args, environment, Console.Out, Console.Error, OpenBrowser, stop.Token); }
catch (OperationCanceledException) { return 1; }

// Commands has checked that this is a web address.
static bool OpenBrowser(string address)
{
    try
    {
        using var opened = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true });
        return true;
    }
    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException) { return false; }
}
