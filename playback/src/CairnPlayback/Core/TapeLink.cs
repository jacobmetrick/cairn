#nullable disable
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace CairnPlayback.Core
{
    /// <summary>
    /// Which links "Open from link…" follows, and what the file is then called (docs/design/tape-downloads.md). The player pastes the
    /// link, so any site will do; only what a browser would not reach for a stranger either is refused: anything but https, and the
    /// player's own machine and network. Game-free and without network code.
    /// </summary>
    public static class TapeLink
    {
        public const int MaxLength = 2048;

        /// <summary>The link as the player gave it, or a refusal the player is told.</summary>
        public static Uri Parse(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > MaxLength || !Uri.TryCreate(text, UriKind.Absolute, out var link)) throw Refused("link.not_a_link", "not a link");
            return Require(link);
        }

        /// <summary>The rules every address keeps, a redirect's too.</summary>
        public static Uri Require(Uri link)
        {
            if (!link.IsAbsoluteUri || link.Scheme != Uri.UriSchemeHttps) throw Refused("link.not_https", "not an https link");
            if (link.UserInfo.Length > 0) throw Refused("link.not_a_link", "a user name in the link");
            // A name with a dot: not localhost, not a machine of the local network, not a bare address.
            string host = link.IdnHost.TrimEnd('.');
            if (link.HostNameType != UriHostNameType.Dns || host.IndexOf('.') < 0 || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) throw LocalAddress();
            return link;
        }

        /// <summary>Where a redirect leads, by the text the site sent: off Windows .NET takes a bare "/path" for a file of this computer.</summary>
        public static Uri Next(Uri link, string location)
        {
            if (location.StartsWith("//", StringComparison.Ordinal)) location = link.Scheme + ":" + location;
            else if (location.StartsWith('/')) location = link.GetLeftPart(UriPartial.Authority) + location;
            if (!Uri.TryCreate(link, location, out var next)) throw Refused("link.not_a_link", "a redirect to no address");
            return Require(next);
        }

        /// <summary>The site as the player is shown it: look-alike letters stay in their plain <c>xn--</c> form.</summary>
        public static string Site(Uri link) => TapeText.Plain(link.IdnHost, 253);

        /// <summary>The site of a link still being typed, or null.</summary>
        public static string SiteOrNull(string text)
        {
            try { return Site(Parse(text)); }
            catch (InvalidDataException) { return null; }
        }

        public static InvalidDataException LocalAddress() => Refused("link.local", "an address of this computer or its network");

        public static InvalidDataException Refused(string key, string english, params object[] args) => Texts.Of(key, args).On(new InvalidDataException(english));

        /// <summary>
        /// An address on the internet, not this machine or its network. 198.18.0.0/15 is let through: it is nobody's network, and
        /// proxy programs answer every name with one of its addresses.
        /// </summary>
        public static bool IsPublic(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            byte[] b = address.GetAddressBytes();
            if (address.AddressFamily == AddressFamily.InterNetwork)
                return !(b[0] is 0 or 10 or 127 or >= 224
                    || (b[0] == 100 && (b[1] & 0xC0) == 64)
                    || (b[0] == 169 && b[1] == 254)
                    || (b[0] == 172 && (b[1] & 0xF0) == 16)
                    || (b[0] == 192 && (b[1] == 168 || (b[1] == 0 && b[2] == 0))));
            if (address.AddressFamily != AddressFamily.InterNetworkV6) return false;
            // IPv4 inside IPv6: NAT64 (64:ff9b::/96) and 6to4 (2002::/16).
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B) return IsPublic(new IPAddress(b.AsSpan(12, 4)));
            if (b[0] == 0x20 && b[1] == 0x02) return IsPublic(new IPAddress(b.AsSpan(2, 4)));
            // The addresses in use on the internet are 2000::/3: loopback, link-local, private and multicast ones are all outside it.
            return (b[0] & 0xE0) == 0x20;
        }

        /// <summary>
        /// The name a downloaded tape is kept under: the link's own file name when it is a tape's, made plain ASCII, else one from the
        /// tape's hash. A name already taken by another tape gets the hash added, so a download never replaces a file.
        /// </summary>
        /// <param name="there">The bytes kept under a name now, or null.</param>
        public static string FileName(Uri link, byte[] tape, Func<string, byte[]> there)
        {
            string hash = Convert.ToHexStringLower(SHA256.HashData(tape), 0, 4);
            string last = Uri.UnescapeDataString(link.AbsolutePath);
            last = last.Substring(last.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            string stem = "";
            string Named(string added) => stem.Substring(0, Math.Min(stem.Length, MaxFile - added.Length - TapeShelf.Extension.Length)) + added + TapeShelf.Extension;
            if (last.EndsWith(TapeShelf.Extension, StringComparison.OrdinalIgnoreCase))
            {
                var sb = new StringBuilder();
                foreach (char c in last.Substring(0, last.Length - TapeShelf.Extension.Length))
                    if (sb.Length < MaxFile) sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_');
                stem = sb.ToString();
            }
            // Windows' device names (CON, COM1) are three or four letters; no Recorder names a tape so shortly.
            if (stem.Trim('_').Length < 5) stem = "shared-" + hash;
            string name = Named("");
            for (int i = 1; there(name) is { } old && !old.AsSpan().SequenceEqual(tape); i++)
                name = Named("-" + hash + (i == 1 ? "" : "-" + i));
            return name;
        }

        /// <summary>Where a tape downloaded on <paramref name="day"/> is kept (the user, 2026-12-24): <c>shared/2026-12-24</c>.</summary>
        public static string FolderOf(DateTime day) => SharedFolder + "/" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The downloaded tapes' folder in Playback's storage, a folder in it for each day.</summary>
        public const string SharedFolder = "shared";

        /// <summary>The longest file name that fits the 72 characters of the game's storage with <see cref="FolderOf"/> before it.</summary>
        private const int MaxFile = 54;
    }
}
