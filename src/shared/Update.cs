using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Rayline
{
    /// A newer build. It comes from a repository that everybody can read and that has nothing but the
    /// setups, so the program needs no key for it, and none can be taken out of it.
    ///
    /// Whoever could change that repository still could not change anybody's computer: what it says is
    /// signed with a key that is not on GitHub, and the setup has to have the sum that stands there.
    sealed class Update
    {
        public const string Page = "https://github.com/xdywnfm-web/rayline-releases/releases/latest";
        const string Place = Page + "/download/";
        const string KeyX = "Wi/5kIpDGPF3Nq2gjRNMA7OsF3wS/DQ83KNotq2YxDk=", KeyY = "DNuZqfUs2PY7cNww+jaOWVsMGnDph5DEoIib8z8cp3o=";

        public int Build { get; private set; }
        public string Version { get; private set; }
        public DateTime Date { get; private set; }
        public List<string> Notes { get; private set; }
        public long Size { get; private set; }
        string file, sum;

        /// Nothing without the right signature, and nothing that is not newer than this program.
        public static Update Read(string text, int own)
        {
            var outside = Json.TryParse(text);
            string payload = outside == null ? null : outside["payload"].AsText, signature = outside == null ? null : outside["signature"].AsText;
            if (payload == null || signature == null || !IsSigned(payload, signature)) return null;
            var j = Json.TryParse(payload);
            if (j == null || j["program"].AsText != Names.App) return null;
            var u = new Update
            {
                Build = (int)j["build"].AsLong(), Version = j["version"].AsText ?? "", Size = j["size"].AsLong(),
                Notes = j["notes"].Items.Select(n => n.AsText).Where(n => n != null).ToList(), file = j["file"].AsText, sum = j["sha256"].AsText,
            };
            DateTime date;
            DateTime.TryParse(j["date"].AsText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date);
            u.Date = date;
            bool good = u.Build > own && u.file != null && u.file.IndexOfAny(new[] { '/', '\\', ':', '?', '%' }) < 0 && u.file.EndsWith(".exe") &&
                u.sum != null && u.sum.Length == 64 && u.Size > 1000000 && u.Size < 500000000;
            return good ? u : null;
        }
        static bool IsSigned(string payload, string signature)
        {
            try
            {
                var key = new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = Convert.FromBase64String(KeyX), Y = Convert.FromBase64String(KeyY) } };
                using (var ec = ECDsa.Create(key))
                    return ec.VerifyData(Encoding.UTF8.GetBytes(payload), Convert.FromBase64String(signature), HashAlgorithmName.SHA256);
            }
            catch (CryptographicException) { return false; }
            catch (FormatException) { return false; }
        }

        /// The ways to ask: over the port of Rayline while it is connected, and as Windows does it.
        static IEnumerable<IWebProxy> Ways(int port)
        {
            if (port > 0) yield return new WebProxy("127.0.0.1", port);
            yield return WebRequest.DefaultWebProxy;
        }
        static HttpWebRequest Ask(string name, IWebProxy way, int milliseconds)
        {
            // GitHub keeps the way to the last release for a while, and for who sends no Accept longer than
            // for others. With a number that nobody has asked for it has to look.
            var ask = (HttpWebRequest)WebRequest.Create(Place + name + "?" + DateTime.UtcNow.Ticks);
            ask.Accept = "*/*";
            ask.Proxy = way;
            ask.Timeout = milliseconds;
            ask.ReadWriteTimeout = 15000;
            ask.UserAgent = "Rayline";
            ask.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            return ask;
        }
        /// Null if there is none. `reached` tells whether somebody has answered at all.
        public static Update Look(int port, out bool reached, int milliseconds = 8000, int own = 0)
        {
            reached = false;
            foreach (var way in Ways(port))
                try
                {
                    using (var answer = Ask("update.json", way, milliseconds).GetResponse())
                    using (var reader = new StreamReader(answer.GetResponseStream(), Encoding.UTF8))
                    {
                        var room = new char[65536];
                        int size = reader.ReadBlock(room, 0, room.Length);
                        reached = true;
                        return Read(new string(room, 0, size), own > 0 ? own : int.Parse(Names.Build));
                    }
                }
                catch (WebException) { }
                catch (IOException) { }
            return null;
        }
        /// The setup in this folder, checked. It stays open, so that nobody can put another file in its
        /// place until it runs.
        public FileStream Fetch(string folder, int port, Action<double> say, CancellationToken stop)
        {
            Directory.CreateDirectory(folder);
            string to = Path.Combine(folder, "RaylineSetup.exe");
            Exception last = null;
            foreach (var way in Ways(port))
            {
                FileStream f = null;
                try
                {
                    using (var answer = Ask(file, way, 15000).GetResponse())
                    using (var from = answer.GetResponseStream())
                    using (var sha = SHA256.Create())
                    {
                        f = new FileStream(to, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                        var room = new byte[1 << 16];
                        long got = 0;
                        for (int n; (n = from.Read(room, 0, room.Length)) > 0;)
                        {
                            stop.ThrowIfCancellationRequested();
                            got += n;
                            if (got > Size) throw new InvalidDataException();
                            f.Write(room, 0, n);
                            sha.TransformBlock(room, 0, n, null, 0);
                            say((double)got / Size);
                        }
                        sha.TransformFinalBlock(room, 0, 0);
                        f.Dispose();
                        // What was read from the network is right. What lies on the disk is looked at once
                        // more, now that only reading is possible.
                        if (got != Size || Hex(sha.Hash) != sum) throw new InvalidDataException();
                        f = new FileStream(to, FileMode.Open, FileAccess.Read, FileShare.Read);
                        using (var again = SHA256.Create()) if (f.Length != Size || Hex(again.ComputeHash(f)) != sum) throw new InvalidDataException();
                        return f;
                    }
                }
                catch (WebException e) { last = e; }
                catch (IOException e) { last = e; }
                catch (InvalidDataException e) { last = e; }
                catch (OperationCanceledException) { if (f != null) f.Dispose(); throw; }
                if (f != null) f.Dispose();
            }
            throw last ?? new IOException();
        }
        static string Hex(byte[] b) { return string.Concat(b.Select(x => x.ToString("x2"))); }
    }
}
