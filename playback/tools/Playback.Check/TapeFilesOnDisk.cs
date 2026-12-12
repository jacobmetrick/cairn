#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

// Tapes read by their OS path: the tools' side of src/CairnPlayback/Core. The mod reads tapes only through its own
// storage and files the player picked (the game side's TapeFiles, Cairn.Mods.OutsideFiles), so these are not in it.
namespace CairnPlayback.Core
{
    public sealed partial class PlaybackTape
    {
        /// <summary>Reads <paramref name="path"/> and its <c>.tail</c> sidecar. Throws <see cref="Cairn.Tape.TapeFormatException"/>
        /// for a file the reader cannot read at all; damage after the header is in <see cref="Tape"/>'s problems.</summary>
        public static PlaybackTape Open(string path)
        {
            var sw = Stopwatch.StartNew();
            var (file, tail) = ReadWithTail(path);
            return Open(file, tail, path, sw);
        }

        /// <summary><see cref="OpenCached(byte[], byte[], string, Stopwatch)"/> of a file and its <c>.tail</c> beside it.</summary>
        public static PlaybackTape OpenCached(string path)
        {
            var sw = Stopwatch.StartNew();
            var (file, tail) = ReadWithTail(path);
            return OpenCached(file, tail, path, sw);
        }

        private static (byte[] File, byte[] Tail) ReadWithTail(string path)
        {
            string tailPath = path + Cairn.Tape.TapeFormat.TailSuffix;
            return (File.ReadAllBytes(path), File.Exists(tailPath) ? File.ReadAllBytes(tailPath) : null);
        }
    }

    /// <summary>The <c>.cairn</c> files of one folder on disk.</summary>
    public sealed class FolderTapeSource : ITapeSource
    {
        private readonly string _dir;
        public FolderTapeSource(string dir, string label, bool own) { _dir = dir; Label = label; Own = own; }
        public string Label { get; }
        public bool Own { get; }
        public IEnumerable<string> Files() =>
            Directory.Exists(_dir) ? Directory.EnumerateFiles(_dir, "*" + TapeShelf.Extension) : Enumerable.Empty<string>();
        public byte[] Read(string file) => File.ReadAllBytes(file);
        public bool HasTail(string file) => File.Exists(file + Cairn.Tape.TapeFormat.TailSuffix);
        public DateTime? Modified(string file) => File.GetLastWriteTimeUtc(file);
    }

    public static partial class TapeShelf
    {
        /// <summary>A tape file's row, as <see cref="Describe(ITapeSource, string)"/>.</summary>
        public static TapeRow Describe(string path, string source, bool own) =>
            Describe(new FolderTapeSource(System.IO.Path.GetDirectoryName(path), source, own), path);
    }
}
