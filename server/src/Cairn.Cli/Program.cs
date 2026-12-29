using Cairn.Cli;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
var environment = new[] { "CAIRN_SERVER", "CAIRN_TOKEN" }.Where(n => Environment.GetEnvironmentVariable(n) != null).ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n)!);
try { return await Commands.RunAsync(args, environment, Console.Out, Console.Error, stop.Token); }
catch (OperationCanceledException) { return 1; }
