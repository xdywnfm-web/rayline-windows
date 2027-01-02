using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rayline
{
    /// Whether calls get through to the server as well as pages do. They take another transport, HTTP/3,
    /// and some networks let it begin and then swallow a part of it or all of it. The core finds that
    /// good enough, because every new connection works again for a moment. Pages notice nothing, and in
    /// a call the voice is gone for a second again and again.
    static class Voice
    {
        /// Resolvers that everybody asks. What answers here is the same size as the video of a call.
        static readonly string[] far = { "1.1.1.1", "8.8.8.8", "9.9.9.9" };

        public sealed class Line
        {
            public int Asked, Lost, Silences, Longest;
            /// One pause can happen to everybody. Without any answer the server may not let such questions out,
            /// and a way that is closed from the start is noticed by the core itself.
            public bool Bad { get { return Asked > 0 && Lost < 100 && (Lost >= 12 || Silences >= 2); } }
            public override string ToString() { return "lost " + Lost + "%, silences " + Silences + ", longest " + Longest + " ms"; }
        }

        /// A flow of UDP through the SOCKS5 port of the core.
        sealed class Flow : IDisposable
        {
            readonly TcpClient control = new TcpClient(AddressFamily.InterNetwork);
            readonly UdpClient words = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            public Flow(int port)
            {
                try
                {
                    if (!control.ConnectAsync(IPAddress.Loopback, port).Wait(2000)) throw new IOException();
                    control.ReceiveTimeout = control.SendTimeout = 4000;
                    var s = control.GetStream();
                    s.Write(new byte[] { 5, 1, 0 }, 0, 3);
                    if (Read(s, 2)[1] != 0) throw new IOException();
                    s.Write(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, 0, 10);
                    var at = Read(s, 10);
                    if (at[1] != 0) throw new IOException();
                    words.Connect(IPAddress.Loopback, at[8] << 8 | at[9]);
                }
                catch { Dispose(); throw; }
            }
            static byte[] Read(Stream s, int size)
            {
                var b = new byte[size];
                for (int n = 0; n < size;)
                {
                    int got = s.Read(b, n, size - n);
                    if (got <= 0) throw new IOException();
                    n += got;
                }
                return b;
            }
            /// A question with a big answer: the keys of a zone, or the notes of a big site.
            public void Ask(int id, bool big)
            {
                var q = new List<byte> { 0, 0, 0, 1 };
                q.AddRange(IPAddress.Parse(far[id % far.Length]).GetAddressBytes());
                q.AddRange(new byte[] { 0, 53, (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1 });
                foreach (var label in big ? id / far.Length % 2 == 0 ? new[] { "org" } : new[] { "google", "com" } : new string[0])
                {
                    q.Add((byte)label.Length);
                    q.AddRange(Encoding.ASCII.GetBytes(label));
                }
                int type = !big ? 2 : id / far.Length % 2 == 0 ? 48 : 16;
                q.AddRange(new byte[] { 0, 0, (byte)type, 0, 1, 0, 0, 41, 4, 208, 0, 0, 128, 0, 0, 0 });
                try { words.Send(q.ToArray(), q.Count); } catch (SocketException) { }
            }
            /// The number of the question, or -1 after this time without an answer.
            public int Hear(int milliseconds)
            {
                words.Client.ReceiveTimeout = Math.Max(1, milliseconds);
                try
                {
                    IPEndPoint from = null;
                    var d = words.Receive(ref from);
                    return d.Length > 12 ? d[10] << 8 | d[11] : -1;
                }
                catch (SocketException) { return -1; }
            }
            public void Dispose() { words.Close(); control.Close(); }
        }

        /// Some seconds like a call with a picture. Null if nothing can be said about it.
        public static Line Try(int port, int milliseconds, CancellationToken stop)
        {
            const int silence = 700;
            try
            {
                using (var flow = new Flow(port))
                {
                    var watch = Stopwatch.StartNew();
                    var asked = new int[far.Length];
                    var heard = new HashSet<int>();
                    var line = new Line();
                    bool over = false;
                    var ask = Task.Run(() =>
                    {
                        for (int id = 0; watch.ElapsedMilliseconds < milliseconds && !stop.IsCancellationRequested; id++)
                        {
                            flow.Ask(id, true);
                            asked[id % far.Length]++;
                            Thread.Sleep(30);
                        }
                        Thread.Sleep(900);
                        Volatile.Write(ref over, true);
                    });
                    long last = -1;
                    while (!Volatile.Read(ref over))
                    {
                        int id = flow.Hear(100);
                        long now = watch.ElapsedMilliseconds;
                        if (id < 0) continue;
                        heard.Add(id);
                        // The way may have to be opened first, and that is no silence.
                        if (last >= 0 && now - last > silence) { line.Silences++; line.Longest = (int)Math.Max(line.Longest, now - last); }
                        last = now;
                    }
                    ask.Wait();
                    if (stop.IsCancellationRequested || asked.Any(n => n < 5)) return null;
                    if (last >= 0 && milliseconds - last > silence) { line.Silences += 2; line.Longest = (int)Math.Max(line.Longest, milliseconds - last); }
                    line.Asked = asked.Sum();
                    line.Lost = Enumerable.Range(0, far.Length).Min(k => 100 - 100 * heard.Count(id => id % far.Length == k) / asked[k]);
                    return line;
                }
            }
            catch (AggregateException) { return null; }
            catch (IOException) { return null; }
            catch (SocketException) { return null; }
            catch (ObjectDisposedException) { return null; }
        }

        /// Goes along with a call: a small question now and then, which drowns in the call itself. True as
        /// soon as UDP falls silent again and again while TCP through the same server answers. If pages take
        /// UDP as well, nobody can be asked about that, and then TCP is tried all the same.
        public static bool Watch(int port, CancellationToken stop, Line line, bool apart = true)
        {
            const int silence = 950, window = 90000, enough = 3, first = 9, many = 30;
            var chance = new Random();
            var bad = new Queue<long>();
            // The server may not reach one of them, and that says nothing about the way to it.
            var use = Enumerable.Range(0, far.Length).ToList();
            var recent = far.Select(f => new Queue<bool>()).ToArray();
            var spoke = new bool[far.Length];
            try
            {
                using (var flow = new Flow(port))
                {
                    var watch = Stopwatch.StartNew();
                    long last = -1;
                    bool noted = false;
                    for (int n = 0; !stop.IsCancellationRequested; n++)
                    {
                        if (n == first)
                        {
                            use = use.Where(k => spoke[k]).ToList();
                            if (use.Count == 0) return false;
                        }
                        int to = use[n % use.Count], id = n % 10000 * far.Length + to;
                        long next = watch.ElapsedMilliseconds + chance.Next(230, 430);
                        flow.Ask(id, false);
                        line.Asked++;
                        bool answered = false;
                        for (long now = watch.ElapsedMilliseconds; now < next; now = watch.ElapsedMilliseconds)
                        {
                            int heard = flow.Hear((int)(next - now));
                            if (heard < 0) continue;
                            spoke[heard % far.Length] = answered = true;
                            last = watch.ElapsedMilliseconds;
                            // A silence counts as one, and its questions are not lost one by one as well.
                            if (noted) foreach (var r in recent) r.Clear();
                            noted = false;
                        }
                        recent[to].Enqueue(answered);
                        if (recent[to].Count > many) recent[to].Dequeue();
                        if (n < first || last < 0) continue;
                        long quiet = watch.ElapsedMilliseconds - last;
                        line.Longest = (int)Math.Max(line.Longest, quiet);
                        line.Lost = use.Min(k => recent[k].Count == 0 ? 0 : 100 * recent[k].Count(r => !r) / recent[k].Count);
                        while (bad.Count > 0 && watch.ElapsedMilliseconds - bad.Peek() > window) bad.Dequeue();
                        bool thin = line.Lost >= 20 && use.All(k => recent[k].Count == many), gone = quiet >= 8000, pause = quiet >= silence && !noted;
                        if (!thin && !gone && !pause) continue;
                        // If pages wait as well, the whole line is bad, and another transport would not help.
                        if (apart && Trace.Ask(Trace.One, port, 2500) == null)
                        {
                            noted = true;
                            last = watch.ElapsedMilliseconds;
                            foreach (var r in recent) r.Clear();
                            continue;
                        }
                        if (thin || gone && apart) return true;
                        // The same silence goes on.
                        if (noted) continue;
                        noted = true;
                        line.Silences++;
                        bad.Enqueue(watch.ElapsedMilliseconds);
                        if (bad.Count >= enough) return true;
                    }
                }
            }
            catch (AggregateException) { }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            return false;
        }

        [DllImport("iphlpapi.dll")]
        static extern int GetExtendedUdpTable(IntPtr table, ref int size, bool sorted, int family, int kind, int reserved);
        /// Discord holds no UDP port until somebody is in a voice channel.
        public static bool IsCalling(ICollection<int> ids)
        {
            return ids.Count > 0 && (Holds(ids, false) || Holds(ids, true));
        }
        static bool Holds(ICollection<int> ids, bool six)
        {
            // MIB_UDPROW_OWNER_PID and MIB_UDP6ROW_OWNER_PID
            int size = 0, row = six ? 28 : 12, family = six ? 23 : 2;
            GetExtendedUdpTable(IntPtr.Zero, ref size, false, family, 1, 0);
            size += 4096;
            var room = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedUdpTable(room, ref size, false, family, 1, 0) != 0) return false;
                int count = Marshal.ReadInt32(room);
                for (int i = 0; i < count; i++)
                {
                    var at = room + 4 + i * row + (six ? 20 : 4);
                    int port = Marshal.ReadByte(at, 0) << 8 | Marshal.ReadByte(at, 1);
                    // 5353 and 1900 only look for devices at home.
                    if (ids.Contains(Marshal.ReadInt32(at, 4)) && port != 5353 && port != 1900) return true;
                }
                return false;
            }
            finally { Marshal.FreeHGlobal(room); }
        }
    }
}
