#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Cairn.Client
{
    /// <summary>
    /// The calls of a Cairn Server that sending and syncing need, without saying how they travel: JSON in the mod (<see cref="JsonServerApi"/>),
    /// gRPC-Web in cairn-cli. The names and numbers are those of <c>server/proto</c>. Every call throws <see cref="ServerException"/> when the server says no.
    /// </summary>
    public interface IServerApi
    {
        Task<ServerLimits> GetLimitsAsync(CancellationToken cancel);
        /// <summary>In the order of the files.</summary>
        Task<IReadOnlyList<FileState>> CheckFilesAsync(IReadOnlyList<LocalFile> files, CancellationToken cancel);
        Task PutFileAsync(string sha256, byte[] bytes, CancellationToken cancel);
        /// <summary>In the order of the files, which are all of one kind.</summary>
        Task<IReadOnlyList<RegisterResult>> RegisterAsync(FileKind kind, IReadOnlyList<LocalFile> files, CancellationToken cancel);
    }

    public sealed class ServerLimits
    {
        public string ServerId = "";
        public long MaxFileBytes;
        public int MaxRegisterItems, MaxCheckItems;
        /// <summary>What a newer server can do beside the first version, such as <c>links</c> and <c>search</c>.</summary>
        public IReadOnlyList<string> Features = Array.Empty<string>();
    }

    public enum FileKind { Tape, RunFile }

    /// <summary>A file on this computer that could be sent.</summary>
    public sealed class LocalFile
    {
        public FileKind Kind;
        /// <summary>The name it keeps on the server, without folders.</summary>
        public string Name = "";
        /// <summary>Reads the bytes when they are needed, so that a long list doesn't fill the memory.</summary>
        public Func<byte[]> Read;

        /// <summary>Somebody else played it.</summary>
        public bool NotMine;
        /// <summary>Send it although it was once deleted for good.</summary>
        public bool Again;
        /// <summary>Run files: written by the mod from what the game told it, not the game's own bytes.</summary>
        public bool FromMod;

        // Filled in by the uploader.
        public string Sha256 = "";
        /// <summary>Tapes: the hash of the recording itself, the same however it is compressed. Empty when it can't be read here.</summary>
        public string ContentHash = "";
        public bool Recompressed;
    }

    /// <summary><c>cairn.v1.FileState</c>.</summary>
    public enum FileState { Unspecified = 0, Needed = 1, Sent = 2, Registered = 3, InTrash = 4, Purged = 5 }

    /// <summary><c>cairn.v1.RegisterOutcome</c>.</summary>
    public enum RegisterOutcome
    {
        Unspecified = 0, Added = 1, AlreadyThere = 2, Replaced = 3, AddedNotRead = 4, InTrash = 5, Purged = 6, NotSent = 7, Broken = 8, Unfinished = 9, BadName = 10,
    }

    public sealed class RegisterResult
    {
        public RegisterOutcome Outcome;
        public string RunId = "", Message = "";
    }

    /// <summary>The calls for keeping copies of the user's tapes on this computer.</summary>
    public interface IChangesApi
    {
        /// <summary>What changed after that number, oldest first: 0 for everything.</summary>
        Task<ServerChanges> ListChangesAsync(long after, CancellationToken cancel);
        /// <summary>One file, checked against its hash.</summary>
        Task<byte[]> GetFileAsync(string sha256, CancellationToken cancel);
        Task<ServerLimits> GetLimitsAsync(CancellationToken cancel);
        /// <summary>Puts a star on a run, or takes it away, and writes its note. Needs the feature <c>search</c> (server 1.2).</summary>
        /// <returns>What the server keeps now.</returns>
        Task<(bool Starred, string Note)> AnnotateAsync(string runId, bool starred, string note, CancellationToken cancel);
    }

    /// <summary>Public links to tapes. Needs the feature <c>links</c> (server 1.1), and a token that may make them.</summary>
    public interface ILinksApi
    {
        Task<IReadOnlyList<ServerLink>> ListLinksAsync(CancellationToken cancel);
        Task<ServerLink> CreateLinkAsync(string tapeId, CancellationToken cancel);
        Task WithdrawLinkAsync(string linkId, CancellationToken cancel);
    }

    public sealed class ServerLink
    {
        public string LinkId = "", TapeId = "", Url = "";
        /// <summary>It works until it is withdrawn.</summary>
        public bool ForGood;
    }

    public sealed class ServerChanges
    {
        /// <summary>Another one than before: the server was put back from a backup, and the numbers start over.</summary>
        public string ServerId = "";
        public List<ServerChange> Changes = new List<ServerChange>();
        public long NextAfter;
        public bool More;
    }

    /// <summary>A run as it is now, or one that is gone.</summary>
    public sealed class ServerChange
    {
        public string RunId = "";
        public bool Purged, InTrash;
        /// <summary>With <see cref="Purged"/>: the run that has its files now. Empty when it was deleted.</summary>
        public string MergedInto = "";
        public List<ServerTape> Tapes = new List<ServerTape>();
        /// <summary>The run's start in Unix seconds, and 0 while the server can't read it. One that was taken over from a tape: when that was.</summary>
        public long Start;
        public string Seed = "";
        /// <summary>The game's run file. Empty when the server has none.</summary>
        public string RunFileSha256 = "", RunFileName = "";
        /// <summary>What the player says of it (server 1.2).</summary>
        public bool Starred;
        public string Note = "";
    }

    public sealed class ServerTape
    {
        public string TapeId = "", Sha256 = "", ContentHash = "", FileName = "";
        /// <summary>The name of the computer it was sent from.</summary>
        public string Computer = "";
        /// <summary>The recording player's seat in a co-op run, from 1. Else 0.</summary>
        public int Seat;
        /// <summary>It holds no account IDs, so it can have a public link.</summary>
        public bool Shareable;
    }

    /// <summary>The server refused, or couldn't be reached. Decide by <see cref="Reason"/> (API document, section 7), never by the message.</summary>
    public sealed class ServerException : IOException
    {
        /// <summary>This client's own reason: something answers at the address, but it is no Cairn Server.</summary>
        public const string NotCairn = "NOT_A_CAIRN_SERVER";
        /// <summary>This client's own reason: the answer is larger than it takes.</summary>
        public const string TooLarge = "ANSWER_TOO_LARGE";
        /// <summary>This client's own reason: the server signs people in at another address, which is in <see cref="Address"/>.</summary>
        public const string OtherAddress = "OTHER_ADDRESS";

        /// <summary>Such as <c>TOKEN_ENDED</c>; empty when there is none.</summary>
        public string Reason { get; }
        /// <summary>The HTTP status, 0 when there was no answer.</summary>
        public int Status { get; }
        /// <summary>With <see cref="OtherAddress"/>: the one to enter, such as <c>cairn.my.org</c>. Never logged.</summary>
        public string Address { get; set; } = "";

        public ServerException(string reason, int status, string message, Exception inner = null) : base(message, inner)
        {
            Reason = reason ?? "";
            Status = status;
        }

        /// <summary>The same call may work later: no answer, a busy server, or an error of its own.</summary>
        public bool WorthRetrying => (Status == 0 && Reason != NotCairn && Reason != TooLarge) || Status == 429 || (Status >= 500 && Reason != "STORAGE_FULL");
    }
}
