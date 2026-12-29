#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Cairn.Tape;

namespace Cairn.Client
{
    /// <summary>What became of one file.</summary>
    public sealed class UploadResult
    {
        public LocalFile File;
        public UploadOutcome Outcome;
        public string RunId = "", Message = "";
    }

    public enum UploadOutcome
    {
        /// <summary>The server has it now, and didn't before.</summary>
        Added,
        /// <summary>The server had it, or a better copy.</summary>
        AlreadyThere,
        /// <summary>It is in the trash there.</summary>
        InTrash,
        /// <summary>It was deleted for good there, so it was not sent.</summary>
        Purged,
        /// <summary>The run isn't finished: later.</summary>
        Unfinished,
        /// <summary>The server can't use this file, now or later.</summary>
        Refused,
        /// <summary>The storage is full: later.</summary>
        StorageFull,
        /// <summary>It can't be read on this computer.</summary>
        Unreadable,
    }

    /// <summary>
    /// Sends files in the API's two steps: asks which are needed, sends those, then says what they are. Files the server has are never sent, so
    /// calling it again with everything is cheap. One bad file doesn't stop the others; a server that can't be reached does
    /// (<see cref="ServerException"/>), and what was sent until then isn't lost.
    /// </summary>
    public sealed class Uploader
    {
        private readonly IServerApi _server;

        public Uploader(IServerApi server) => _server = server;

        /// <param name="done">Told of each file as soon as its result is known.</param>
        public async Task<IReadOnlyList<UploadResult>> UploadAsync(IEnumerable<LocalFile> files, Action<UploadResult> done, CancellationToken cancel)
        {
            var results = new List<UploadResult>();
            void Done(LocalFile file, UploadOutcome outcome, string message = "", string run = "")
            {
                var result = new UploadResult { File = file, Outcome = outcome, Message = message, RunId = run };
                results.Add(result);
                done?.Invoke(result);
            }

            var limits = await _server.GetLimitsAsync(cancel).ConfigureAwait(false);
            int most = Math.Max(1, Math.Min(limits.MaxCheckItems, limits.MaxRegisterItems));
            bool full = false;
            foreach (var kind in files.GroupBy(f => f.Kind))
            {
                foreach (var part in kind.Chunk(most))
                {
                    var known = part.Where(f => Describe(f, limits, Done)).ToList();
                    if (known.Count == 0) continue;
                    var states = await _server.CheckFilesAsync(known, cancel).ConfigureAwait(false);
                    var register = new List<LocalFile>();
                    for (int i = 0; i < known.Count; i++)
                    {
                        var file = known[i];
                        switch (i < states.Count ? states[i] : FileState.Needed)
                        {
                            case FileState.Registered: Done(file, UploadOutcome.AlreadyThere); break;
                            case FileState.InTrash: Done(file, UploadOutcome.InTrash); break;
                            case FileState.Purged when !file.Again: Done(file, UploadOutcome.Purged); break;
                            case FileState.Sent: register.Add(file); break;
                            default:
                                if (full) { Done(file, UploadOutcome.StorageFull); break; }
                                if (!Read(file, out byte[] bytes, out string why)) { Done(file, UploadOutcome.Unreadable, why); break; }
                                try
                                {
                                    await _server.PutFileAsync(file.Sha256, bytes, cancel).ConfigureAwait(false);
                                    register.Add(file);
                                }
                                // The next, smaller file could still fit, but would leave runs half there. The player has to make room first.
                                catch (ServerException e) when (e.Reason == "STORAGE_FULL") { full = true; Done(file, UploadOutcome.StorageFull, e.Message); }
                                catch (ServerException e) when (e.Reason == "WRONG_HASH") { Done(file, UploadOutcome.Unreadable, "The file changed while it was sent."); }
                                break;
                        }
                    }
                    if (register.Count == 0) continue;
                    var answers = await _server.RegisterAsync(kind.Key, register, cancel).ConfigureAwait(false);
                    for (int i = 0; i < register.Count; i++)
                    {
                        var answer = i < answers.Count ? answers[i] : new RegisterResult();
                        Done(register[i], Outcome(answer.Outcome), answer.Message, answer.RunId);
                    }
                }
            }
            return results;
        }

        private static UploadOutcome Outcome(RegisterOutcome outcome) => outcome switch
        {
            RegisterOutcome.Added or RegisterOutcome.Replaced or RegisterOutcome.AddedNotRead => UploadOutcome.Added,
            RegisterOutcome.AlreadyThere => UploadOutcome.AlreadyThere,
            RegisterOutcome.InTrash => UploadOutcome.InTrash,
            RegisterOutcome.Purged => UploadOutcome.Purged,
            RegisterOutcome.Unfinished => UploadOutcome.Unfinished,
            _ => UploadOutcome.Refused,
        };

        private static bool Read(LocalFile file, out byte[] bytes, out string why)
        {
            try
            {
                bytes = file.Read();
                why = "";
                return bytes != null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                bytes = null;
                why = e.Message;
                return false;
            }
        }

        /// <summary>Fills in the hashes. False: the file is done with already.</summary>
        private static bool Describe(LocalFile file, ServerLimits limits, Action<LocalFile, UploadOutcome, string, string> done)
        {
            if (!Read(file, out byte[] bytes, out string why)) { done(file, UploadOutcome.Unreadable, why, ""); return false; }
            if (bytes.Length > limits.MaxFileBytes) { done(file, UploadOutcome.Refused, "The file is too large for the server.", ""); return false; }
            file.Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (file.Kind != FileKind.Tape) return true;
            try
            {
                var (_, index) = TapeReader.ReadSummary(bytes);
                if (index == null) { done(file, UploadOutcome.Unfinished, "", ""); return false; }
                if (index.Sha256 != null) file.ContentHash = Convert.ToHexString(index.Sha256).ToLowerInvariant();
                file.Recompressed = index.Repacked;
            }
            // From a newer Recorder, or damaged. The server decides: it may be newer than this client.
            catch (Exception e) when (e is TapeFormatException || e is CborException) { }
            return true;
        }
    }
}
