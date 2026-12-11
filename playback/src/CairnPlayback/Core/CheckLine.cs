#nullable disable
using System.Globalization;

namespace CairnPlayback.Core
{
    /// <summary>
    /// One result line of an unattended check (<c>--cairn-check</c>), in the old Playback's layout so sts2-envs'
    /// <c>sts2env.ps1 check</c>, the judge and the measures parsers read it unchanged (sts2-envs TESTING.md 8.1,
    /// contract 2): tab-separated result, steps, seconds, recording label, detail, recording damage.
    /// </summary>
    public static class CheckLine
    {
        public const string Columns = "result\tsteps\tseconds\trecording\tfirst divergence or reason\trecording damage";

        public static string Format(string result, string steps, double? seconds, string label, string detail, string damage) =>
            string.Join("\t", result, Clean(steps), seconds is double s ? s.ToString("0.0##", CultureInfo.InvariantCulture) : "-",
                Clean(label), Clean(detail), Clean(damage));

        /// <summary>The label of one seek: the tape's file name, then the floor (sts2env.ps1 matches the prefix).</summary>
        public static string SeekLabel(string fileName, int floor) => $"{fileName} at floor {floor}";

        private static string Clean(string s) => string.IsNullOrEmpty(s) ? "-" : s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
