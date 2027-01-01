using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Rayline
{
    /// The firewall around the tunnel. A program can tie itself to Wi-Fi, another card can take the
    /// traffic, and when the bridge falls, its card goes with all routes. Nothing of that may lead
    /// out with the own address.
    ///
    /// The session is a dynamic one: whatever ends this process, Windows takes the filters away. So
    /// nobody can be left without a network.
    sealed class Filter : IDisposable
    {
        [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineOpen0(IntPtr server, uint authentication, IntPtr identity, IntPtr session, out IntPtr engine);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engine);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerAdd0(IntPtr engine, IntPtr layer, IntPtr security);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterAdd0(IntPtr engine, IntPtr filter, IntPtr security, out ulong id);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterDeleteById0(IntPtr engine, ulong id);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionCommit0(IntPtr engine);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionAbort0(IntPtr engine);
        [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmGetAppIdFromFileName0(string file, out IntPtr blob);
        [DllImport("fwpuclnt.dll")] static extern void FwpmFreeMemory0(ref IntPtr memory);

        static readonly Guid Ours = new Guid("6b1f0c8e-5a0d-4b7e-9d25-3c0e9d7a7f11");
        static readonly Guid Connect4 = new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82");
        static readonly Guid Connect6 = new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
        static readonly Guid Accept4 = new Guid("e1cd9fe7-f4b5-4273-96c0-592e487b8650");
        static readonly Guid Accept6 = new Guid("a3b42c97-9f04-4672-b87e-cee9c483257f");
        static readonly Guid Error4 = new Guid("41390100-564c-4b32-bc1d-718048354d7c");
        static readonly Guid Error6 = new Guid("7fb03b60-7b8d-4dfa-badd-980176fc4e12");
        static readonly Guid[] Every = { Connect4, Accept4, Connect6, Accept6 };
        static readonly Guid[] Four = { Connect4, Accept4 };
        static readonly Guid[] Sixth = { Connect6, Accept6 };
        static readonly Guid Remote = new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
        static readonly Guid Interface = new Guid("4cd62a49-59c3-4969-b7f3-bda5d32890a4");
        static readonly Guid Protocol = new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
        static readonly Guid LocalPort = new Guid("0c1ba1af-5765-453f-af22-a8f791ac775b");
        static readonly Guid RemotePort = new Guid("c35a604d-d22b-4e1a-91b4-68f674ee674b");
        static readonly Guid Flags = new Guid("632ce23b-5167-435c-86d7-e903684aa80c");
        static readonly Guid Program = new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971");

        /// The network at home: the router, a printer, files on another computer. Nothing of it
        /// leaves the house.
        static readonly string[] Near4 =
            { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "224.0.0.0/4", "255.255.255.255/32" };
        static readonly string[] Near6 = { "fe80::/10", "ff00::/8", "fc00::/7" };

        IntPtr engine;
        readonly List<IntPtr> memory = new List<IntPtr>();
        readonly List<ulong> card = new List<ulong>();

        public Filter(IEnumerable<IPAddress> servers)
        {
            var session = Room(72);
            Name(session, 16);
            // FWPM_SESSION_FLAG_DYNAMIC, and a limit for the wait on others.
            Marshal.WriteInt32(session, 32, 1);
            Marshal.WriteInt32(session, 36, 5000);
            Check(FwpmEngineOpen0(IntPtr.Zero, 10, IntPtr.Zero, session, out engine));
            try
            {
                Check(FwpmTransactionBegin0(engine, 0));
                var layer = Room(72);
                Write(layer, 0, Ours);
                Name(layer, 16);
                Marshal.WriteInt16(layer, 64, unchecked((short)0xFFFF));
                Check(FwpmSubLayerAdd0(engine, layer, IntPtr.Zero));

                Add(Every, 15, true, Is(Flags, 3, 1, 6));
                // Whatever goes to the server itself, as on the Mac. Some antivirus programs take the
                // connection of the core and make it anew in their own name.
                foreach (var server in servers)
                    Add(server.AddressFamily == AddressFamily.InterNetworkV6 ? Sixth : Four, 14, true,
                        Net(server + (server.AddressFamily == AddressFamily.InterNetworkV6 ? "/128" : "/32")));
                Add(Every, 14, true, App(Names.BridgeFile));
                // An address from the router, and the neighbours of IPv6.
                Add(Four, 13, true, Is(Protocol, 1, 17), Is(LocalPort, 2, 68), Is(RemotePort, 2, 67));
                Add(Sixth, 13, true, Is(Protocol, 1, 17), Is(LocalPort, 2, 546), Is(RemotePort, 2, 547));
                // A router on the way says that a packet was too long. Unheard, long transfers would hang.
                Add(new[] { Accept4 }, 13, true, Is(Protocol, 1, 1), Is(LocalPort, 2, 3));
                Add(new[] { Accept6 }, 13, true, Is(Protocol, 1, 58), Is(LocalPort, 2, 2));
                for (int type = 133; type <= 137; type++) Add(Sixth, 13, true, Is(Protocol, 1, 58), Is(LocalPort, 2, type));
                // The router would tell the names to the provider, and the outer address to any program
                // that asks for it (NAT-PMP, PCP, UPnP).
                foreach (int port in new[] { 53, 853, 1900, 5351 }) Add(Every, 11, false, Is(RemotePort, 2, port));
                foreach (var net in Near4) Add(Four, 10, true, Net(net));
                foreach (var net in Near6) Add(Sixth, 10, true, Net(net));
                Add(Every, 0, false);
                // Somebody can still send to a program that was there before the tunnel. Windows itself would
                // answer from the own address that nobody is at home.
                foreach (var net in Near4.Concat(new[] { "127.0.0.0/8" })) Add(new[] { Error4 }, 10, true, Net(net));
                foreach (var net in Near6.Concat(new[] { "::1/128" })) Add(new[] { Error6 }, 10, true, Net(net));
                Add(new[] { Error4, Error6 }, 0, false);
                Check(FwpmTransactionCommit0(engine));
            }
            catch
            {
                FwpmTransactionAbort0(engine);
                Dispose();
                throw;
            }
            finally { Free(); }
        }
        /// A new card comes with every start of the bridge.
        public void Open(ulong luid)
        {
            Check(FwpmTransactionBegin0(engine, 0));
            try
            {
                foreach (var id in card) FwpmFilterDeleteById0(engine, id);
                card.Clear();
                // HTTP/3 of a browser would be a tunnel in a tunnel. Refused at once, the browser
                // takes TCP and loses no time. The bridge drops it as well.
                card.AddRange(Add(new[] { Connect4, Connect6 }, 13, false, Long(Interface, luid), Is(Protocol, 1, 17), Is(RemotePort, 2, 443)));
                card.AddRange(Add(Every, 12, true, Long(Interface, luid)));
                card.AddRange(Add(new[] { Error4, Error6 }, 12, true, Long(Interface, luid)));
                Check(FwpmTransactionCommit0(engine));
            }
            catch { FwpmTransactionAbort0(engine); throw; }
            finally { Free(); }
        }
        public void Dispose()
        {
            if (engine != IntPtr.Zero) FwpmEngineClose0(engine);
            engine = IntPtr.Zero;
        }

        /// Whether an address is at home or on this computer.
        public static bool IsNear(IPAddress a)
        {
            if (IPAddress.IsLoopback(a)) return true;
            var nets = a.AddressFamily == AddressFamily.InterNetworkV6 ? Near6 : Near4;
            return nets.Any(net =>
            {
                var parts = net.Split('/');
                byte[] x = a.GetAddressBytes(), y = IPAddress.Parse(parts[0]).GetAddressBytes();
                int left = int.Parse(parts[1]);
                for (int i = 0; left > 0; i++, left -= 8)
                {
                    int mask = left >= 8 ? 255 : 255 << 8 - left & 255;
                    if ((x[i] & mask) != (y[i] & mask)) return false;
                }
                return true;
            });
        }

        // MARK: the structures of fwpmtypes.h

        struct Condition { public Guid Field; public int Match, Type; public long Value; }
        static Condition Is(Guid field, int type, long value, int match = 0)
        {
            return new Condition { Field = field, Match = match, Type = type, Value = value };
        }
        Condition Long(Guid field, ulong value)
        {
            var p = Room(8);
            Marshal.WriteInt64(p, unchecked((long)value));
            return Is(field, 4, p.ToInt64());
        }
        Condition Net(string net)
        {
            var parts = net.Split('/');
            var address = IPAddress.Parse(parts[0]).GetAddressBytes();
            int length = int.Parse(parts[1]);
            if (address.Length == 4)
            {
                // Both numbers in the order of this computer.
                var p = Room(8);
                Marshal.WriteInt32(p, address[0] << 24 | address[1] << 16 | address[2] << 8 | address[3]);
                Marshal.WriteInt32(p, 4, length == 0 ? 0 : -1 << 32 - length);
                return Is(Remote, 256, p.ToInt64());
            }
            var six = Room(17);
            Marshal.Copy(address, 0, six, 16);
            Marshal.WriteByte(six, 16, (byte)length);
            return Is(Remote, 257, six.ToInt64());
        }
        Condition App(string file)
        {
            IntPtr blob;
            Check(FwpmGetAppIdFromFileName0(file, out blob));
            // A copy, so that everything is freed in one way.
            int size = Marshal.ReadInt32(blob);
            var bytes = new byte[size];
            Marshal.Copy(Marshal.ReadIntPtr(blob, 8), bytes, 0, size);
            FwpmFreeMemory0(ref blob);
            IntPtr data = Room(size), own = Room(16);
            Marshal.Copy(bytes, 0, data, size);
            Marshal.WriteInt32(own, size);
            Marshal.WriteIntPtr(own, 8, data);
            return Is(Program, 12, own.ToInt64());
        }
        List<ulong> Add(Guid[] layers, int weight, bool permit, params Condition[] conditions)
        {
            var ids = new List<ulong>();
            foreach (var layer in layers)
            {
                var list = Room(40 * Math.Max(1, conditions.Length));
                for (int i = 0; i < conditions.Length; i++)
                {
                    Write(list, 40 * i, conditions[i].Field);
                    Marshal.WriteInt32(list, 40 * i + 16, conditions[i].Match);
                    Marshal.WriteInt32(list, 40 * i + 24, conditions[i].Type);
                    Marshal.WriteInt64(list, 40 * i + 32, conditions[i].Value);
                }
                var f = Room(200);
                Name(f, 16);
                Write(f, 64, layer);
                Write(f, 80, Ours);
                Marshal.WriteInt32(f, 96, 1);
                Marshal.WriteByte(f, 104, (byte)weight);
                Marshal.WriteInt32(f, 112, conditions.Length);
                Marshal.WriteIntPtr(f, 120, conditions.Length == 0 ? IntPtr.Zero : list);
                Marshal.WriteInt32(f, 128, permit ? 0x1002 : 0x1001);
                ulong id;
                Check(FwpmFilterAdd0(engine, f, IntPtr.Zero, out id));
                ids.Add(id);
            }
            return ids;
        }
        IntPtr Room(int size)
        {
            var p = Marshal.AllocHGlobal(size);
            memory.Add(p);
            Marshal.Copy(new byte[size], 0, p, size);
            return p;
        }
        void Name(IntPtr p, int at)
        {
            var name = Marshal.StringToHGlobalUni(Names.App);
            memory.Add(name);
            Marshal.WriteIntPtr(p, at, name);
        }
        static void Write(IntPtr p, int at, Guid id) { Marshal.Copy(id.ToByteArray(), 0, p + at, 16); }
        void Free()
        {
            foreach (var p in memory) Marshal.FreeHGlobal(p);
            memory.Clear();
        }
        static void Check(uint error)
        {
            if (error != 0) throw new Win32Exception(unchecked((int)error), "WFP 0x" + error.ToString("x8"));
        }
    }
}
