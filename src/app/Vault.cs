using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rayline
{
    /// A profile of this computer. Everything that the window tells of it is read from client.json.
    public sealed class Profile
    {
        public string Id, Name, Digest;
        public DateTime Added;
        /// The list of this app: what goes past the server.
        public string Sites = "";
        public bool Home;
        /// A padding for all private endpoints instead of the one in the file.
        public string Padding;
        internal Json Client;

        /// Without the reserve, which is another program on this computer.
        IEnumerable<Json> Ends { get { return Client["endpoints"].Items.Where(e => e["transport"].AsText != "socks5"); } }
        public bool HasReserve { get { return Client["endpoints"].Items.Any(e => e["transport"].AsText == "socks5"); } }
        static string Transport(Json end)
        {
            switch (end["transport"].AsText)
            {
                case null: return "xhttp-h2";
                case "kvant-h2": return "https-h2";
                case "kvant-h3": return "https-h3";
                case "kvant-h3-datagram": return "https-h3-datagram";
                case "kvant-ech": return "ech-h2";
                default: return end["transport"].AsText;
            }
        }
        static bool IsPrivate(Json end) { return Transport(end).StartsWith("https-") || Transport(end) == "ech-h2"; }
        static string Short(string mode)
        {
            switch (mode)
            {
                case "https-h2": return "h2";
                case "https-h3": return "h3";
                case "https-h3-datagram": return "h3 datagram";
                case "ech-h2": return "ech";
                default: return mode;
            }
        }
        List<string> Modes { get { return Ends.Select(Transport).Distinct().ToList(); } }
        public bool IsEch { get { return Ends.All(e => Transport(e) == "ech-h2"); } }
        public bool IsAllPrivate { get { return Ends.All(IsPrivate); } }
        public string Transports { get { return "Kvant " + string.Join(", ", Modes.Select(Short)); } }
        public string Method
        {
            get
            {
                if (IsEch) return "Kvant ech";
                if (!IsAllPrivate) return Modes.Count > 1 ? "Kvant VLESS" : Modes[0] == "raw" ? "Kvant raw" : "Kvant xhttp";
                if (Modes.Count == 1) return Transports;
                return Modes.Contains("https-h2") ? "Kvant h2 и h3" : "Kvant h3";
            }
        }
        /// Where the servers are, without the ports.
        public List<string> Hosts { get { return Ends.Select(e => Port.Parts(e["address"].AsText ?? "").Key).Distinct().ToList(); } }
        public string Addresses
        {
            get
            {
                return string.Join(" + ", Hosts.Select(h =>
                {
                    IPAddress ip;
                    return !IPAddress.TryParse(h, out ip) ? "DNS" : ip.GetAddressBytes().Length == 4 ? "IPv4" : "IPv6";
                }).Distinct());
            }
        }
        public bool HasOnlyAddresses { get { IPAddress ip; return Hosts.All(h => IPAddress.TryParse(h, out ip)); } }
        static string PaddingOf(Json end) { return end["padding"].AsText ?? "opening"; }
        public List<string> Paddings { get { return Ends.Where(IsPrivate).Select(PaddingOf).Distinct().ToList(); } }
        public bool CanChoosePadding { get { return IsAllPrivate && Paddings.Count == 1; } }
        public static readonly string[] Choices = { "balanced", "cover", "shield", "efficient" };
        public static string Title(string padding)
        {
            return padding == "4k" ? "4K" : padding.Length == 0 ? "" : char.ToUpperInvariant(padding[0]) + padding.Substring(1);
        }
        public bool NoLocalDns { get { return Client["no_local_dns"].AsBool; } }
        public bool HasDns { get { return !Client["local_dns"].IsNull; } }
        public int Rules { get { return Client["routes"].Count; } }
        public long Limit { get { return Client["limits"]["max_connections"].AsLong(1024); } }
        /// What the owner of the file sends past the server. It cannot be changed here.
        public bool HasDirectRules
        {
            get
            {
                return Client["routes"].Items.Any(r => r["via"].AsText == "direct" || r["fallback"].Items.Any(f => f.AsText == "direct"));
            }
        }
        public int SiteCount { get { return Sites.Split('\n').Count(l => l.Split('#')[0].Trim().Length > 0); } }
        public string Past
        {
            get
            {
                int count = SiteCount;
                var known = string.Join(" · ", new[] { Home ? "Домашняя сеть" : null, count > 0 ? "Сайты: " + count : null }.Where(w => w != null));
                if (HasDirectRules) return known.Length == 0 ? "По правилам профиля" : known + " и по правилам";
                return known.Length == 0 ? "Ничего" : known;
            }
        }
        /// Made by a version that had another first message, see src/modern.rs.
        public bool HasOldLook
        {
            get
            {
                return Ends.Where(IsPrivate).Any(e => !new[] { "cover", "4k" }.Contains(PaddingOf(e)) ||
                    e["hello"].AsText != "chrome" || e["opening"].AsText != "early");
            }
        }
        public Issue EchProblem
        {
            get
            {
                if (!IsEch || Ends.Any(e => e["ech"].IsNull || e["ca"].IsNull)) return Issue.EchRequired;
                if (!HasOnlyAddresses) return Issue.EchAddress;
                return SiteCount > 0 || HasDirectRules ? Issue.EchDirect : null;
            }
        }

        /// Sites take the other transport of the profile, as the one of the file does not get through here.
        public bool OtherWay;
        string Named(string mode)
        {
            var end = Ends.FirstOrDefault(e => Transport(e) == mode);
            return end == null ? null : end["name"].AsText;
        }
        static bool IsForSites(Json route, string h2, string h3)
        {
            return route["network"].AsText == "tcp" && route["ports"].Count + route["domains"].Count + route["ips"].Count + route["lists"].Count == 0 &&
                (route["via"].AsText == h2 || route["via"].AsText == h3);
        }
        /// Everything goes over UDP, and the file names no other way. The same server answers over TCP as
        /// well, as it is a web site there, and takes the same login.
        bool IsOnlyUdp
        {
            get
            {
                var all = Ends.ToList();
                return all.Count == 1 && Transport(all[0]).StartsWith("https-h3") && all[0]["ech"].IsNull && Client["endpoints"].Count == 1 && Client["routes"].Count == 0;
            }
        }
        /// The same server takes TCP over HTTP/2 and over HTTP/3, and the profile has both.
        public bool HasOtherWay
        {
            get
            {
                if (IsOnlyUdp) return true;
                string h2 = Named("https-h2"), h3 = Named("https-h3-datagram") ?? Named("https-h3");
                return h2 != null && h3 != null && Client["routes"].Items.Any(r => IsForSites(r, h2, h3));
            }
        }
        /// What sites take now.
        public string SitesOver
        {
            get
            {
                if (IsOnlyUdp) return OtherWay ? "HTTP/2" : "HTTP/3";
                string h2 = Named("https-h2"), h3 = Named("https-h3-datagram") ?? Named("https-h3");
                var route = Client["routes"].Items.FirstOrDefault(r => IsForSites(r, h2, h3));
                return route == null ? null : route["via"].AsText == h3 != OtherWay ? "HTTP/3" : "HTTP/2";
            }
        }

        /// Calls take TCP like the pages, because this network spoils UDP on its way to the server.
        public bool CallsByTcp;
        /// Since when. Networks change, so it is tried anew after some days.
        public DateTime CallsSince;
        static bool IsForCalls(Json route, string h2, string h3)
        {
            return route["network"].AsText == "udp" && route["ports"].Count + route["domains"].Count + route["ips"].Count + route["lists"].Count == 0 &&
                h2 != null && h3 != null && route["via"].AsText == h3;
        }
        public bool CanMoveCalls
        {
            get
            {
                if (IsOnlyUdp) return true;
                string h2 = Named("https-h2"), h3 = Named("https-h3-datagram") ?? Named("https-h3");
                return Client["routes"].Items.Any(r => IsForCalls(r, h2, h3));
            }
        }

        static Json Lead(string network, string way)
        {
            var r = Json.Object();
            r["network"] = network;
            r["via"] = way;
            return r;
        }
        /// UDP does not do well on this network, so nothing takes it any more. False if something has to.
        public bool LeaveUdp()
        {
            bool sites = SitesOver == "HTTP/3";
            if (sites && (OtherWay || !HasOtherWay)) return false;
            if (sites) OtherWay = true;
            if (CanMoveCalls) (CallsByTcp, CallsSince) = (true, DateTime.UtcNow);
            return true;
        }
        /// The pages took TCP in the file and have been moved to UDP, because TCP is the worse one here.
        public bool NeedsUdp { get { return OtherWay && SitesOver == "HTTP/3"; } }

        /// The settings for one run. The file of the profile stays as it came.
        internal Json Run(int port, bool onlyEch)
        {
            var c = Json.Parse(Client.ToString());
            c["listen"] = "127.0.0.1:" + port;
            // At the end nobody waits for flows that are still open.
            if (c["limits"].Is == Json.Kind.Object) c["limits"]["drain_secs"] = 1;
            if (IsOnlyUdp)
            {
                if (OtherWay || CallsByTcp)
                {
                    var udp = c["endpoints"].Items.First();
                    var tcp = Json.Parse(udp.ToString());
                    string one = udp["name"].AsText ?? "https-h3", two = "https-h2";
                    udp["name"] = one;
                    tcp["name"] = two;
                    tcp["transport"] = two;
                    tcp.Remove("udp_repair");
                    c["endpoints"] = Json.List(tcp, udp);
                    c["routes"] = Json.List(Lead("tcp", OtherWay ? two : one), Lead("udp", CallsByTcp ? two : one));
                }
            }
            else if (OtherWay && HasOtherWay)
            {
                string h2 = Named("https-h2"), h3 = Named("https-h3-datagram") ?? Named("https-h3");
                foreach (var r in c["routes"].Items.Where(r => IsForSites(r, h2, h3)))
                {
                    bool quic = r["via"].AsText == h3;
                    r["via"] = quic ? h2 : h3;
                    if (quic) r.Remove("fallback"); else r["fallback"] = Json.List(h2);
                }
            }
            if (CallsByTcp && CanMoveCalls && !IsOnlyUdp)
            {
                string h2 = Named("https-h2"), h3 = Named("https-h3-datagram") ?? Named("https-h3");
                foreach (var r in c["routes"].Items.Where(r => IsForCalls(r, h2, h3))) { r["via"] = h2; r.Remove("fallback"); }
            }
            if (Padding != null && CanChoosePadding) foreach (var e in c["endpoints"].Items.Where(IsPrivate)) e["padding"] = Padding;
            if (onlyEch)
            {
                c["no_local_dns"] = true;
                c["race_delay_ms"] = 0;
                foreach (var e in c["endpoints"].Items.Where(IsPrivate)) { e.Remove("fast_reuse"); e["opening"] = "confirmed"; }
            }
            return c;
        }
        /// Ports that the profile itself needs.
        public List<int> OwnPorts
        {
            get
            {
                int port;
                return int.TryParse(Port.Parts(Client["local_dns"]["listen"].AsText ?? "").Value, out port) ? new List<int> { port } : new List<int>();
            }
        }
        internal Json Info()
        {
            var i = Json.Object();
            i["id"] = Id;
            i["name"] = Name;
            i["added"] = Added.ToUniversalTime().ToString("o");
            i["digest"] = Digest;
            i["sites"] = Sites;
            i["home"] = Home;
            i["padding"] = Padding;
            i["other"] = OtherWay;
            if (CallsByTcp) i["calls"] = CallsSince.ToUniversalTime().ToString("o");
            return i;
        }
    }

    /// The share opens only with its code.
    sealed class NeedsCode : Exception { }

    /// What `kvant share` prints beside a profile: 25 characters in five groups.
    public static class Code
    {
        public const int Length = 25;
        public static string Letters(string text) { return new string(text.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray()); }
        /// As it was printed, also out of a message around it.
        public static string Grouped(string text)
        {
            var printed = Regex.Match(text.ToUpperInvariant(), "[0-9A-Z]{5}([ –—-][0-9A-Z]{5}){4}");
            string all = Letters(printed.Success ? printed.Value : text);
            if (all.Length > Length) all = all.Substring(0, Length);
            return string.Join("-", Enumerable.Range(0, (all.Length + 4) / 5).Select(i => all.Substring(5 * i, Math.Min(5, all.Length - 5 * i))));
        }
        public static bool IsComplete(string text) { return Letters(text).Length == Length; }
        /// The keyboard has the Russian layout.
        public static bool IsCyrillic(string text) { return text.Any(c => c >= 0x400 && c <= 0x4FF); }
    }

    public static class Port
    {
        /// Host and port of an address.
        public static KeyValuePair<string, string> Parts(string address)
        {
            int colon = address.LastIndexOf(':');
            return colon < 0 ? new KeyValuePair<string, string>(address, "")
                : new KeyValuePair<string, string>(address.Substring(0, colon).Trim('[', ']'), address.Substring(colon + 1));
        }
        public static bool IsGood(int port) { return port >= 1024 && port <= 65535; }
        /// What a person types or pastes as a port. Of a whole address only the end counts.
        public static string Digits(string text)
        {
            if (text.Contains(".") && !text.Contains(":")) return "";
            string end = text.Split(':').Last();
            end = new string(end.Where(c => c >= '0' && c <= '9').ToArray());
            return end.Length > 5 ? end.Substring(0, 5) : end;
        }
    }

    /// One folder for each profile. Nobody but this person, the administrators and Windows can read
    /// it. No file, no name and no address of a profile gets into a log.
    sealed class Vault
    {
        readonly string root, core;
        const int Most = 1048576;
        public const string Line = "kvant://share/";

        public Vault(string home, string core)
        {
            root = Path.Combine(home, "Profiles");
            this.core = core;
        }
        public string Folder(Profile p) { return Path.Combine(root, p.Id); }

        public List<Profile> All()
        {
            var all = new List<Profile>();
            if (!Directory.Exists(root)) return all;
            foreach (var dir in Directory.GetDirectories(root))
            {
                Guid id;
                if (!Guid.TryParse(Path.GetFileName(dir), out id)) continue;
                try { all.Add(Open(dir)); }
                catch (Exception e) when (e is IOException || e is FormatException || e is UnauthorizedAccessException || e is Issue) { Log.Note("a profile cannot be read"); }
            }
            return all.OrderBy(p => p.Added).ToList();
        }
        static Profile Open(string dir)
        {
            // Without its name a server still works, so that is no reason to hide it.
            string about = Path.Combine(dir, "info.json");
            var i = File.Exists(about) ? Json.TryParse(File.ReadAllText(about)) : null;
            if (i == null || i.Is != Json.Kind.Object)
            {
                Log.Note("a server has lost its name");
                i = Json.Object();
                i["name"] = "Сервер";
                i["digest"] = Digest(Files(Path.Combine(dir, "client.json")));
            }
            DateTime added, calls;
            DateTime.TryParse(i["added"].AsText, null, System.Globalization.DateTimeStyles.RoundtripKind, out added);
            bool byTcp = DateTime.TryParse(i["calls"].AsText, null, System.Globalization.DateTimeStyles.RoundtripKind, out calls);
            return new Profile
            {
                Id = Path.GetFileName(dir), Name = i["name"].AsText ?? "Сервер", Added = added, Digest = i["digest"].AsText,
                Sites = i["sites"].AsText ?? "", Home = i["home"].AsBool, Padding = i["padding"].AsText, OtherWay = i["other"].AsBool,
                CallsByTcp = byTcp, CallsSince = calls,
                Client = Json.Parse(File.ReadAllText(Path.Combine(dir, "client.json"))),
            };
        }
        // MARK: nothing of it gets lost

        string Spare { get { return Path.Combine(Path.GetDirectoryName(root), "Spare"); } }
        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) if (Path.GetFileName(f) != Settings) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        }
        static IEnumerable<string> Folders(string of)
        {
            Guid id;
            return Directory.Exists(of) ? Directory.GetDirectories(of).Where(d => Guid.TryParse(Path.GetFileName(d), out id)) : new string[0];
        }
        /// Right before an update. The setup leaves these folders alone, but a server that is lost cannot
        /// be had again without its owner.
        public void Save()
        {
            try
            {
                Delete(Spare);
                foreach (var dir in Folders(root)) Copy(dir, Path.Combine(Spare, Path.GetFileName(dir)));
            }
            catch (IOException) { Log.Note("no spare copy"); }
            catch (UnauthorizedAccessException) { Log.Note("no spare copy"); }
        }
        /// Right after it: brings back what is missing, and then the copy goes, because the logins are in it.
        public int Recover()
        {
            int back = 0;
            try
            {
                foreach (var dir in Folders(Spare))
                {
                    string own = Path.Combine(root, Path.GetFileName(dir));
                    if (File.Exists(Path.Combine(own, "client.json")) && File.Exists(Path.Combine(own, "info.json"))) continue;
                    Copy(dir, own);
                    back++;
                }
                Delete(Spare);
            }
            catch (IOException) { Log.Note("the spare copy is not readable"); }
            catch (UnauthorizedAccessException) { Log.Note("the spare copy is not readable"); }
            if (back > 0) Log.Note("servers brought back: " + back);
            return back;
        }
        /// What an interrupted import has left. The login is in there.
        public void Tidy()
        {
            if (!Directory.Exists(root)) return;
            foreach (var dir in Directory.GetDirectories(root, ".new-*")) Delete(dir);
        }
        static void Delete(string dir)
        {
            // A scanner may still look at the files.
            for (int n = 0; n < 5 && Directory.Exists(dir); n++)
                try { Directory.Delete(dir, true); }
                catch (IOException) { System.Threading.Thread.Sleep(150); }
                catch (UnauthorizedAccessException) { System.Threading.Thread.Sleep(150); }
        }
        static void Write(string file, string text)
        {
            string fresh = file + ".new";
            File.WriteAllText(fresh, text, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(fresh, file, null); else File.Move(fresh, file);
        }
        static byte[] Read(string file, int most = Most)
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > most) throw Issue.File;
            return File.ReadAllBytes(file);
        }

        // MARK: adding

        /// A file .rayline, a client.json or its folder.
        public Profile Add(string path)
        {
            try
            {
                if (File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() == ".rayline") return Share(Read(path), null);
                if (Directory.Exists(path)) path = Path.Combine(path, "client.json");
                if (Path.GetFileName(path).ToLowerInvariant() == "server.json") throw Issue.Server;
                if (Path.GetExtension(path).ToLowerInvariant() != ".json" || !File.Exists(path)) throw Issue.Missing;
                return Store(Files(path));
            }
            catch (IOException) { throw Issue.File; }
            catch (UnauthorizedAccessException) { throw Issue.File; }
        }
        /// A file of `kvant share` or the line of one. The code goes through the input of the core and
        /// never into its arguments, which other programs can read.
        public Profile Share(byte[] share, string code)
        {
            string tmp = Temporary();
            try
            {
                string copy = Path.Combine(tmp, "profile.rayline"), client = Path.Combine(tmp, "client");
                File.WriteAllBytes(copy, share);
                var said = Run("import --file profile.rayline --dir client --listen 127.0.0.1:1080", tmp, code == null ? "" : code + "\n");
                if (said.Code != 0)
                {
                    bool line = Encoding.ASCII.GetString(share, 0, Math.Min(share.Length, Line.Length)) == Line;
                    var problem = Refused(said.Error);
                    if (problem == Issue.NeedsCode) throw new NeedsCode();
                    throw line && problem == Issue.Damaged ? Issue.CutLine : problem;
                }
                return Store(Files(Path.Combine(client, "client.json")));
            }
            finally { Delete(tmp); }
        }
        /// The texts of `Problem` in src/share.rs.
        public static Issue Refused(string error)
        {
            if (error.Contains("opens only with its code")) return Issue.NeedsCode;
            if (error.Contains("typing error in the code") || error.Contains("the code has")) return Issue.CodeTypo;
            if (error.Contains("belongs to another share")) return Issue.CodeWrong;
            if (error.Contains("is damaged or not complete")) return Issue.Damaged;
            if (error.Contains("has a newer format")) return Issue.Newer;
            return Issue.Share;
        }
        Helper.Said Run(string arguments, string folder, string input = null, int seconds = 30)
        {
            try { return Helper.Run(core, arguments, folder, input, seconds); }
            catch (System.ComponentModel.Win32Exception) { throw Issue.Engine; }
        }
        string Temporary()
        {
            try
            {
                string tmp = Path.Combine(root, ".new-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                return tmp;
            }
            catch (IOException) { throw Issue.Storage; }
            catch (UnauthorizedAccessException) { throw Issue.Storage; }
        }

        /// The profile with everything that it names, each by its plain name beside it.
        static List<KeyValuePair<string, byte[]>> Files(string file)
        {
            var data = Read(file);
            var c = Json.TryParse(Encoding.UTF8.GetString(data));
            if (c == null) throw Issue.Profile;
            if (c["role"].AsText == "server") throw Issue.Server;
            int ends = c["endpoints"].Items.Count();
            if (c["role"].AsText != "client" || ends < 1 || ends > 16) throw Issue.Profile;
            if (!c["forward"].IsNull) throw Issue.Forward;
            var all = new List<KeyValuePair<string, byte[]>> { new KeyValuePair<string, byte[]>("client.json", data) };
            string folder = Path.GetDirectoryName(Path.GetFullPath(file));
            var certificates = c["endpoints"].Items.Select(e => e["ca"].AsText).Concat(new[] { c["local_dns"]["upstream"]["ca"].AsText });
            foreach (var name in certificates.Where(n => n != null).Distinct().OrderBy(n => n, StringComparer.Ordinal))
            {
                if (!Regex.IsMatch(name, @"^[^.\\/:*?""<>|\x00-\x1f][^\\/:*?""<>|\x00-\x1f]{0,150}\.pem$", RegexOptions.IgnoreCase)) throw Issue.Certificate;
                byte[] pem;
                try { pem = Read(Path.Combine(folder, name)); } catch (Issue) { throw Issue.Certificate; }
                string text = Encoding.ASCII.GetString(pem).ToUpperInvariant();
                if (text.Contains("PRIVATE KEY")) throw Issue.Server;
                if (!text.Contains("-----BEGIN CERTIFICATE-----")) throw Issue.Certificate;
                all.Add(new KeyValuePair<string, byte[]>(name, pem));
            }
            foreach (var name in c["routes"].Items.SelectMany(r => r["lists"].Items).Select(l => l.AsText).Distinct().OrderBy(n => n, StringComparer.Ordinal))
            {
                if (name == null || !Regex.IsMatch(name, @"^[A-Za-z0-9_-][A-Za-z0-9._-]{0,150}$") ||
                    new[] { "client.json", "info.json", "run.json", "past.txt" }.Contains(name.ToLowerInvariant())) throw Issue.Lists;
                byte[] list;
                try { list = Read(Path.Combine(folder, name), 4 * Most); } catch (Issue) { throw Issue.Lists; }
                if (Encoding.ASCII.GetString(list).Contains("PRIVATE KEY")) throw Issue.Server;
                all.Add(new KeyValuePair<string, byte[]>(name, list));
            }
            return all;
        }
        static string Digest(IEnumerable<KeyValuePair<string, byte[]>> files)
        {
            using (var sha = SHA256.Create())
            {
                var all = new MemoryStream();
                foreach (var f in files)
                {
                    var name = Encoding.UTF8.GetBytes(f.Key + "\0");
                    all.Write(name, 0, name.Length);
                    all.Write(sha.ComputeHash(f.Value), 0, 32);
                }
                return Convert.ToBase64String(sha.ComputeHash(all.ToArray()));
            }
        }
        Profile Store(List<KeyValuePair<string, byte[]>> files)
        {
            var known = All();
            string digest = Digest(files);
            var same = known.FirstOrDefault(p => p.Digest == digest);
            if (same != null) return same;
            string tmp = Temporary();
            try
            {
                foreach (var f in files) File.WriteAllBytes(Path.Combine(tmp, f.Key), f.Value);
                if (Run("check -c client.json", tmp).Code != 0) throw Issue.Profile;
                string name = "Мой сервер";
                for (int i = 2; known.Any(p => p.Name == name); i++) name = "Сервер " + i;
                var fresh = new Profile { Id = Guid.NewGuid().ToString("D"), Name = name, Added = DateTime.UtcNow, Digest = digest };
                Write(Path.Combine(tmp, "info.json"), fresh.Info().ToString());
                Directory.Move(tmp, Folder(fresh));
                return Open(Folder(fresh));
            }
            catch (IOException) { throw Issue.Storage; }
            catch (UnauthorizedAccessException) { throw Issue.Storage; }
            finally { Delete(tmp); }
        }

        // MARK: changing

        public void Rename(Profile p, string value)
        {
            string name = value.Trim();
            if (name.Length < 1 || name.Length > 36 || name.Any(char.IsControl) ||
                All().Any(o => o.Id != p.Id && string.Equals(o.Name, name, StringComparison.CurrentCultureIgnoreCase)))
                throw new Issue("Выберите другое имя", "Подойдёт уникальное имя длиной от 1 до 36 символов.");
            string old = p.Name;
            p.Name = name;
            try { Save(p); } catch (Issue) { p.Name = old; throw; }
        }
        public void Save(Profile p)
        {
            try { Write(Path.Combine(Folder(p), "info.json"), p.Info().ToString()); }
            catch (IOException) { throw Issue.Storage; }
            catch (UnauthorizedAccessException) { throw Issue.Storage; }
        }
        public void Remove(Profile p)
        {
            Delete(Folder(p));
            if (Directory.Exists(Folder(p))) throw Issue.Storage;
        }
        /// Asks the server first, so this can take a while. Only a complete new file takes the place
        /// of the old one.
        public Profile Renew(Profile p)
        {
            Verify(p);
            string tmp = Temporary();
            try
            {
                var names = Files(Path.Combine(Folder(p), "client.json"));
                foreach (var f in names) File.WriteAllBytes(Path.Combine(tmp, f.Key), f.Value);
                if (Run("modernize -c client.json", tmp, null, 60).Code != 0) throw Issue.Renew;
                var files = Files(Path.Combine(tmp, "client.json"));
                string old = p.Digest;
                p.Digest = Digest(files);
                Write(Path.Combine(Folder(p), "client.json"), Encoding.UTF8.GetString(files[0].Value));
                try { Save(p); } catch (Issue) { p.Digest = old; throw; }
                return Open(Folder(p));
            }
            catch (IOException) { throw Issue.Storage; }
            finally { Delete(tmp); }
        }

        // MARK: one run

        /// The files are still those that were added.
        public void Verify(Profile p)
        {
            try { if (Digest(Files(Path.Combine(Folder(p), "client.json"))) != p.Digest) throw Issue.Changed; }
            catch (IOException) { throw Issue.Changed; }
        }
        const string Settings = "run.json", List = "past.txt";
        /// Writes the settings for the core. The list of sites goes in a file beside them, which the
        /// core reads and judges itself.
        /// With all traffic the home network stays outside of the tunnel anyway.
        public void Prepare(Profile p, int port, bool onlyEch, bool all)
        {
            Verify(p);
            if (onlyEch && p.EchProblem != null) throw p.EchProblem;
            Settle(p, Folder(p), port, onlyEch, p.Sites, p.Home && !all);
        }
        void Settle(Profile p, string folder, int port, bool onlyEch, string sites, bool home)
        {
            try
            {
                Write(Path.Combine(folder, Settings), p.Run(port, onlyEch).ToString());
                string what = home ? " private" : "", list = "";
                File.Delete(Path.Combine(folder, List));
                if (sites.Split('\n').Any(l => l.Split('#')[0].Trim().Length > 0))
                {
                    Write(Path.Combine(folder, List), sites.Replace("\r", ""));
                    list = " --list " + List;
                }
                if (what + list == "") return;
                // Named sites are found by the DNS of this computer, and the window says so.
                var said = Run("route add -c " + Settings + " direct" + what + list + (list == "" ? "" : " --local-dns"), folder);
                if (said.Code == 0) return;
                var line = Regex.Match(said.Error, @"line (\d+) of");
                throw line.Success ? Issue.Site(int.Parse(line.Groups[1].Value)) : Issue.Lists;
            }
            catch (IOException) { throw Issue.Storage; }
            catch (UnauthorizedAccessException) { throw Issue.Storage; }
        }
        /// The core tries the list on a copy before it is kept.
        public void SetSites(Profile p, string sites, bool home)
        {
            sites = string.Join("\n", sites.Replace("\r", "").Split('\n').Select(l => l.Trim())).Trim();
            string tmp = Temporary();
            try
            {
                foreach (var f in Files(Path.Combine(Folder(p), "client.json"))) File.WriteAllBytes(Path.Combine(tmp, f.Key), f.Value);
                Settle(p, tmp, 1080, false, sites, home);
            }
            finally { Delete(tmp); }
            string old = p.Sites;
            bool was = p.Home;
            p.Sites = sites;
            p.Home = home;
            try { Save(p); } catch (Issue) { p.Sites = old; p.Home = was; throw; }
        }
        /// The login stands in there as well, and nobody needs it after the run.
        public void Clean(Profile p)
        {
            try { File.Delete(Path.Combine(Folder(p), Settings)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public string RunArguments { get { return "run -c " + Settings; } }
    }
}
