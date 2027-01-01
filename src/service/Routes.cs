using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Rayline
{
    /// What the network of this computer looks like, and the one change that is made to it:
    /// the way to the server stays outside of the tunnel.
    static class Routes
    {
        // MIB_IPFORWARD_ROW2 and its neighbours, by their offsets.
        const int Row = 104, RowIndex = 8, RowPrefix = 12, RowLength = 40, RowNext = 44, RowMetric = 84, RowProtocol = 88;
        const int Card = 1352, CardType = 1128, CardStatus = 1156, CardText = 542;

        [DllImport("iphlpapi.dll")] static extern int GetIpForwardTable2(ushort family, out IntPtr table);
        [DllImport("iphlpapi.dll")] static extern void FreeMibTable(IntPtr table);
        [DllImport("iphlpapi.dll")] static extern void InitializeIpForwardEntry(byte[] row);
        [DllImport("iphlpapi.dll")] static extern int CreateIpForwardEntry2(byte[] row);
        [DllImport("iphlpapi.dll")] static extern int DeleteIpForwardEntry2(byte[] row);
        [DllImport("iphlpapi.dll")]
        static extern int GetBestRoute2(IntPtr luid, int index, IntPtr source, byte[] target, uint options, byte[] row, byte[] bestSource);
        [DllImport("iphlpapi.dll")] static extern int GetIpInterfaceEntry(byte[] row);
        [DllImport("iphlpapi.dll")] static extern int GetIfEntry2(byte[] row);
        [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode)]
        static extern int ConvertInterfaceAliasToLuid(string alias, out ulong luid);
        [DllImport("iphlpapi.dll")]
        static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool sorted, int family, int kind, int reserved);
        [DllImport("iphlpapi.dll")] static extern int SetTcpEntry(int[] row);
        [DllImport("dnsapi.dll")] static extern bool DnsFlushResolverCache();

        public static byte[] Socket(IPAddress a)
        {
            var b = new byte[28];
            bool six = a.AddressFamily == AddressFamily.InterNetworkV6;
            b[0] = (byte)(six ? 23 : 2);
            a.GetAddressBytes().CopyTo(b, six ? 8 : 4);
            return b;
        }
        static IPAddress Address(byte[] row, int at)
        {
            bool six = BitConverter.ToUInt16(row, at) == 23;
            return new IPAddress(row.Skip(at + (six ? 8 : 4)).Take(six ? 16 : 4).ToArray());
        }

        public sealed class Way
        {
            public ulong Luid;
            public int Index;
            public IPAddress Next;
            public int Length;
            public long Metric;
            public bool Same(Way other) { return other != null && Luid == other.Luid && Next.Equals(other.Next); }
        }
        static Way Read(byte[] row)
        {
            return new Way
            {
                Luid = BitConverter.ToUInt64(row, 0), Index = BitConverter.ToInt32(row, RowIndex), Next = Address(row, RowNext),
                Length = row[RowLength], Metric = BitConverter.ToUInt32(row, RowMetric),
            };
        }
        /// The way that Windows would take now.
        public static Way Best(IPAddress to)
        {
            var row = new byte[Row];
            return GetBestRoute2(IntPtr.Zero, 0, IntPtr.Zero, Socket(to), 0, row, new byte[28]) == 0 ? Read(row) : null;
        }
        /// All ways to everywhere, the best first. The one of the tunnel has other prefixes.
        static List<Way> Defaults(AddressFamily family)
        {
            var all = new List<Way>();
            IntPtr table;
            if (GetIpForwardTable2((ushort)(family == AddressFamily.InterNetworkV6 ? 23 : 2), out table) != 0) return all;
            try
            {
                int count = Marshal.ReadInt32(table);
                for (int i = 0; i < count; i++)
                {
                    var row = new byte[Row];
                    Marshal.Copy(table + 8 + i * Row, row, 0, Row);
                    if (row[RowLength] != 0) continue;
                    var way = Read(row);
                    var card = new byte[168];
                    card[0] = (byte)(family == AddressFamily.InterNetworkV6 ? 23 : 2);
                    BitConverter.GetBytes(way.Luid).CopyTo(card, 8);
                    if (GetIpInterfaceEntry(card) != 0 || card[156] == 0) continue;
                    way.Metric += BitConverter.ToUInt32(card, 148);
                    all.Add(way);
                }
            }
            finally { FreeMibTable(table); }
            return all.OrderBy(w => w.Metric).ToList();
        }
        static byte[] CardOf(ulong luid)
        {
            var row = new byte[Card];
            BitConverter.GetBytes(luid).CopyTo(row, 0);
            return GetIfEntry2(row) == 0 ? row : null;
        }
        static readonly string[] Words = { "wireguard", "wintun", "tap-", "openvpn", "vpn", "tunnel" };
        /// A card that only exists in software and leads into another tunnel.
        static bool IsTunnel(Way way)
        {
            var card = CardOf(way.Luid);
            if (card == null) return false;
            int type = BitConverter.ToInt32(card, CardType);
            string text = Encoding.Unicode.GetString(card, CardText, 514).Split('\0')[0].ToLowerInvariant();
            return type == 53 || type == 131 || type != 23 && Words.Any(text.Contains);
        }
        static bool IsPhone(Way way)
        {
            var card = CardOf(way.Luid);
            return card != null && BitConverter.ToInt32(card, CardType) == 23;
        }
        /// The router of the usual way out. PPP is a VPN if there is another way beside it, else
        /// it is how this home gets its internet.
        public static Way Out(AddressFamily family = AddressFamily.InterNetwork)
        {
            var real = Defaults(family).Where(w => !IsTunnel(w)).ToList();
            return real.FirstOrDefault(w => !IsPhone(w)) ?? real.FirstOrDefault();
        }
        /// Whether something else takes the traffic already.
        public static bool OtherTunnel(Way way, ulong own)
        {
            foreach (var ip in new[] { "9.9.9.9", "93.184.215.14", "151.101.1.1", "203.0.113.9" })
            {
                var best = Best(IPAddress.Parse(ip));
                if (best != null && best.Luid != way.Luid && best.Luid != own) return true;
            }
            return false;
        }
        /// Whether all goes into our card.
        public static bool Holds(ulong own)
        {
            return new[] { "9.9.9.9", "203.0.113.9" }.All(ip =>
            {
                var best = Best(IPAddress.Parse(ip));
                return best != null && best.Luid == own;
            });
        }

        // MARK: the way to the server

        sealed class Past { public IPAddress Server; public Way Way; }
        static byte[] RowOf(Past p)
        {
            var row = new byte[Row];
            InitializeIpForwardEntry(row);
            BitConverter.GetBytes(p.Way.Luid).CopyTo(row, 0);
            BitConverter.GetBytes(0).CopyTo(row, RowIndex);
            Socket(p.Server).CopyTo(row, RowPrefix);
            row[RowLength] = (byte)(p.Server.AddressFamily == AddressFamily.InterNetworkV6 ? 128 : 32);
            Socket(p.Way.Next).CopyTo(row, RowNext);
            BitConverter.GetBytes(0).CopyTo(row, RowMetric);
            BitConverter.GetBytes(3).CopyTo(row, RowProtocol);
            return row;
        }
        static readonly List<Past> added = new List<Past>();
        static string Record { get { return Path.Combine(Service.State, "routes"); } }

        /// One route for each server over the usual router. A server in the same network has a
        /// better one already than the tunnel will have.
        public static bool LeadPast(IEnumerable<IPAddress> servers)
        {
            TakeBack();
            foreach (var server in servers)
            {
                var way = Out(server.AddressFamily);
                var best = Best(server);
                if (best != null && best.Length > 1 && !IsTunnel(best)) continue;
                if (way == null)
                {
                    // Another server of the profile may still be there over the other family.
                    if (server.AddressFamily == AddressFamily.InterNetworkV6) continue;
                    return false;
                }
                var past = new Past { Server = server, Way = way };
                // First the note: a route that nobody knows of would stay.
                added.Add(past);
                Keep();
                int error = CreateIpForwardEntry2(RowOf(past));
                // ERROR_OBJECT_ALREADY_EXISTS: somebody has made the same one, and it stays his.
                if (error == 5010) { added.Remove(past); Keep(); }
                else if (error != 0) { Log.Note("route: error " + error); return false; }
            }
            return true;
        }
        public static void TakeBack()
        {
            foreach (var p in added) DeleteIpForwardEntry2(RowOf(p));
            added.Clear();
            Keep();
        }
        static void Keep()
        {
            try
            {
                if (added.Count == 0) { File.Delete(Record); return; }
                File.WriteAllLines(Record, added.Select(p => p.Server + " " + p.Way.Next + " " + p.Way.Luid));
            }
            catch (IOException) { Log.Note("the note about the routes was not written"); }
        }
        /// What a hard end of this service has left. A restart of Windows forgets these routes itself.
        public static void Tidy()
        {
            if (!File.Exists(Record)) return;
            foreach (var line in File.ReadAllLines(Record))
            {
                var words = line.Split(' ');
                IPAddress server, next;
                ulong luid;
                if (words.Length == 3 && IPAddress.TryParse(words[0], out server) && IPAddress.TryParse(words[1], out next) &&
                    ulong.TryParse(words[2], out luid))
                    added.Add(new Past { Server = server, Way = new Way { Luid = luid, Next = next } });
            }
            TakeBack();
        }

        // MARK: the card of the tunnel

        /// Zero if there is none.
        public static ulong Ours()
        {
            ulong luid;
            return ConvertInterfaceAliasToLuid(Names.Card, out luid) == 0 && CardOf(luid) != null ? luid : 0;
        }
        public static bool IsUp(ulong luid)
        {
            var card = luid == 0 ? null : CardOf(luid);
            return card != null && BitConverter.ToInt32(card, CardStatus) == 1;
        }
        [DllImport("iphlpapi.dll")] static extern int SetIpInterfaceEntry(byte[] row);
        /// Windows asks the card with the smallest number for names first. Elsewhere such a question only
        /// runs into the closed firewall and into its time limit.
        public static void PutFirst(ulong luid)
        {
            foreach (byte family in new byte[] { 2, 23 })
            {
                var row = new byte[168];
                row[0] = family;
                BitConverter.GetBytes(luid).CopyTo(row, 8);
                if (GetIpInterfaceEntry(row) != 0) continue;
                row[44] = 0;
                BitConverter.GetBytes(1).CopyTo(row, 148);
                // For IPv4 Windows takes the row back only without this.
                BitConverter.GetBytes(0).CopyTo(row, 144);
                int error = SetIpInterfaceEntry(row);
                if (error != 0) Log.Note("metric: error " + error);
            }
        }
        public static void ForgetNames() { DnsFlushResolverCache(); }

        // MARK: who listens, and old connections

        /// Rows of state, local address and port, remote address and port, process.
        static List<int[]> Connections(int kind)
        {
            var all = new List<int[]>();
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, kind, 0);
            for (int i = 0; i < 5; i++)
            {
                size += 4096;
                var room = Marshal.AllocHGlobal(size);
                try
                {
                    int error = GetExtendedTcpTable(room, ref size, false, 2, kind, 0);
                    if (error == 122) continue;
                    if (error != 0) return all;
                    int count = Marshal.ReadInt32(room);
                    for (int n = 0; n < count; n++)
                    {
                        var row = new int[6];
                        Marshal.Copy(room + 4 + n * 24, row, 0, 6);
                        all.Add(row);
                    }
                    return all;
                }
                finally { Marshal.FreeHGlobal(room); }
            }
            return all;
        }
        static int PortOf(int raw) { return (raw & 0xFF) << 8 | raw >> 8 & 0xFF; }
        /// The process of the core that listens there, zero without one. Another program on that port
        /// must not get all the traffic.
        public static int CoreOn(int port)
        {
            foreach (var row in Connections(3))
            {
                if (PortOf(row[2]) != port || new IPAddress(BitConverter.GetBytes(row[1])).ToString() != "127.0.0.1") continue;
                if (string.Equals(FileOf(row[5]), Names.CoreFile, StringComparison.OrdinalIgnoreCase)) return row[5];
            }
            return 0;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int id);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder name, ref int size);
        public static string FileOf(int id)
        {
            // PROCESS_QUERY_LIMITED_INFORMATION
            var process = OpenProcess(0x1000, false, id);
            if (process == IntPtr.Zero) return null;
            try
            {
                var name = new StringBuilder(1024);
                int size = name.Capacity;
                return QueryFullProcessImageNameW(process, 0, name, ref size) ? name.ToString() : null;
            }
            finally { CloseHandle(process); }
        }
        /// What was open before the tunnel hangs now, as nothing goes past it any more. Closed, the
        /// programs connect again at once.
        public static void CloseOld(ICollection<IPAddress> servers, int core)
        {
            foreach (var row in Connections(5))
            {
                var local = new IPAddress(BitConverter.GetBytes(row[1]));
                var remote = new IPAddress(BitConverter.GetBytes(row[3]));
                // 2 is a program that listens, 11 waits for its end.
                if (row[0] == 2 || row[0] == 11 || row[5] == core || row[5] == 0) continue;
                if (IPAddress.IsLoopback(local) || local.ToString() == Tunnel.Own) continue;
                if (servers.Contains(remote) || Filter.IsNear(remote)) continue;
                // MIB_TCP_STATE_DELETE_TCB
                SetTcpEntry(new[] { 12, row[1], row[2], row[3], row[4] });
            }
        }
    }
}
