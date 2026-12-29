namespace Cairn.Server;

/// <summary>The server's random ID, from the database. A restored server gets a new one, so that clients sync from the start (design 9.2).</summary>
public sealed class ServerIdentity
{
    public Guid Id { get; internal set; }
}
