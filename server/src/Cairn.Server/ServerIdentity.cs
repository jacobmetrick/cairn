namespace Cairn.Server;

/// <summary>The server's random ID. A restored server gets a new one, so that clients sync from the start (design 9.2).</summary>
public sealed class ServerIdentity
{
    public Guid Id { get; } = Guid.NewGuid();
}
