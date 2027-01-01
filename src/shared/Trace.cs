using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading.Tasks;

namespace Rayline
{
    /// Asks which address the world sees. A page of Cloudflare tells it, and so does its DNS over UDP.
    static class Trace
    {
        public const string One = "1.1.1.1", Six = "2606:4700:4700::1111", Name = "www.cloudflare.com";

        /// Over the local port of the core if there is one, else the usual way of Windows, without any
        /// proxy. Null without an answer.
        public static string Ask(string host, int viaPort, int milliseconds)
        {
            TcpClient client = null;
            var end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            try
            {
                bool six = host.Contains(":");
                IPAddress address;
                if (viaPort > 0)
                {
                    client = new TcpClient(AddressFamily.InterNetwork);
                    if (!client.ConnectAsync(IPAddress.Loopback, viaPort).Wait(Left(end))) return null;
                }
                else if (IPAddress.TryParse(host, out address))
                {
                    client = new TcpClient(address.AddressFamily);
                    if (!client.ConnectAsync(address, 443).Wait(Left(end))) return null;
                }
                else
                {
                    var lookup = Dns.GetHostAddressesAsync(host);
                    if (!lookup.Wait(Left(end))) return null;
                    address = Array.Find(lookup.Result, a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (address == null) return null;
                    client = new TcpClient(AddressFamily.InterNetwork);
                    if (!client.ConnectAsync(address, 443).Wait(Left(end))) return null;
                }
                client.NoDelay = true;
                client.ReceiveTimeout = client.SendTimeout = Left(end);
                var net = client.GetStream();
                if (viaPort > 0)
                {
                    string place = six ? "[" + host + "]:443" : host + ":443";
                    Write(net, "CONNECT " + place + " HTTP/1.1\r\nHost: " + place + "\r\n\r\n");
                    // Only the head: what follows belongs to TLS.
                    string head = "";
                    while (!head.EndsWith("\r\n\r\n") && head.Length < 4096)
                    {
                        int b = net.ReadByte();
                        if (b < 0) return null;
                        head += (char)b;
                    }
                    if (!head.StartsWith("HTTP/1.1 200")) return null;
                }
                client.ReceiveTimeout = client.SendTimeout = Left(end);
                using (var tls = new SslStream(net, false))
                {
                    // The certificate is checked by Windows, also for an address instead of a name.
                    if (!tls.AuthenticateAsClientAsync(host, null, SslProtocols.Tls12, false).Wait(Left(end))) return null;
                    Write(tls, "GET /cdn-cgi/trace HTTP/1.1\r\nHost: " + (six ? "[" + host + "]" : host) +
                        "\r\nUser-Agent: curl/8\r\nAccept: */*\r\nConnection: close\r\n\r\n");
                    var text = new StringBuilder();
                    var room = new byte[4096];
                    while (text.Length < 16384)
                    {
                        client.ReceiveTimeout = Left(end);
                        int n = tls.Read(room, 0, room.Length);
                        if (n <= 0) break;
                        text.Append(Encoding.ASCII.GetString(room, 0, n));
                        string ip = Find(text.ToString());
                        if (ip != null) return ip;
                    }
                    return null;
                }
            }
            catch (AggregateException) { return null; }
            catch (AuthenticationException) { return null; }
            catch (IOException) { return null; }
            catch (SocketException) { return null; }
            catch (ObjectDisposedException) { return null; }
            catch (InvalidOperationException) { return null; }
            finally { if (client != null) client.Close(); }
        }
        static readonly Random chance = new Random();
        public enum Flow { Good, Frozen, Unknown }
        /// Whether more than a few pages come through. Some providers let every connection begin and freeze
        /// it after the first 16 KB or so. The login works then, and so does every small question, but no
        /// site opens.
        public static Flow Weigh(int viaPort)
        {
            // One connection can also end by itself, so a second one begins when the first is late.
            var one = Task.Run(() => Carry(viaPort));
            if (one.Wait(1500) && one.Result != Flow.Frozen) return one.Result;
            var two = Task.Run(() => Carry(viaPort));
            int first = Task.WaitAny(one, two);
            var (a, b) = first == 0 ? (one, two) : (two, one);
            return a.Result != Flow.Frozen ? a.Result : b.Result;
        }
        static Flow Carry(int viaPort)
        {
            const string host = "speed.cloudflare.com";
            const int silence = 3500;
            // Who watches the line must not see the same amount after every start.
            int size;
            lock (chance) size = chance.Next(90000, 340000);
            TcpClient client = null;
            try
            {
                client = new TcpClient(AddressFamily.InterNetwork);
                IPAddress to = IPAddress.Loopback;
                if (viaPort == 0)
                {
                    var lookup = Dns.GetHostAddressesAsync(host);
                    if (!lookup.Wait(silence)) return Flow.Unknown;
                    to = Array.Find(lookup.Result, a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (to == null) return Flow.Unknown;
                }
                if (!client.ConnectAsync(to, viaPort == 0 ? 443 : viaPort).Wait(silence)) return Flow.Unknown;
                client.NoDelay = true;
                client.ReceiveTimeout = client.SendTimeout = silence;
                var net = client.GetStream();
                if (viaPort > 0)
                {
                    Write(net, "CONNECT " + host + ":443 HTTP/1.1\r\nHost: " + host + ":443\r\n\r\n");
                    string head = "";
                    while (!head.EndsWith("\r\n\r\n") && head.Length < 4096)
                    {
                        int b = net.ReadByte();
                        if (b < 0) return Flow.Frozen;
                        head += (char)b;
                    }
                    // The server does not want to go there, and that says nothing about the way to it.
                    if (!head.StartsWith("HTTP/1.1 200")) return Flow.Unknown;
                }
                using (var tls = new SslStream(net, false))
                {
                    if (!tls.AuthenticateAsClientAsync(host, null, SslProtocols.Tls12, false).Wait(silence)) return Flow.Frozen;
                    Write(tls, "GET /__down?bytes=" + size + " HTTP/1.1\r\nHost: " + host + "\r\nUser-Agent: curl/8\r\nAccept: */*\r\nConnection: close\r\n\r\n");
                    var room = new byte[16384];
                    int got = 0;
                    // A slow line is not a frozen one: only silence counts.
                    for (var end = DateTime.UtcNow.AddSeconds(12); DateTime.UtcNow < end && got < size;)
                    {
                        int n = tls.Read(room, 0, room.Length);
                        if (n <= 0) break;
                        if (got == 0 && !Encoding.ASCII.GetString(room, 0, Math.Min(n, 16)).StartsWith("HTTP/1.1 200")) return Flow.Unknown;
                        got += n;
                        if (got < size && DateTime.UtcNow.AddMilliseconds(300) >= end) return Flow.Good;
                    }
                    return got >= size ? Flow.Good : Flow.Frozen;
                }
            }
            catch (AggregateException e) { return e.InnerException is AuthenticationException ? Flow.Unknown : Flow.Frozen; }
            catch (IOException) { return Flow.Frozen; }
            catch (SocketException) { return Flow.Unknown; }
            catch (ObjectDisposedException) { return Flow.Frozen; }
            catch (InvalidOperationException) { return Flow.Frozen; }
            finally { if (client != null) client.Close(); }
        }
        /// Whether a site answers at all, with whatever.
        public static bool Opens(string host, string path, int viaPort, int milliseconds)
        {
            TcpClient client = null;
            var end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            try
            {
                client = new TcpClient(AddressFamily.InterNetwork);
                var to = IPAddress.Loopback;
                if (viaPort == 0)
                {
                    var lookup = Dns.GetHostAddressesAsync(host);
                    if (!lookup.Wait(Left(end))) return false;
                    to = Array.Find(lookup.Result, a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (to == null) return false;
                }
                if (!client.ConnectAsync(to, viaPort == 0 ? 443 : viaPort).Wait(Left(end))) return false;
                client.ReceiveTimeout = client.SendTimeout = Left(end);
                var net = client.GetStream();
                if (viaPort > 0)
                {
                    Write(net, "CONNECT " + host + ":443 HTTP/1.1\r\nHost: " + host + ":443\r\n\r\n");
                    string head = "";
                    while (!head.EndsWith("\r\n\r\n") && head.Length < 4096)
                    {
                        int b = net.ReadByte();
                        if (b < 0) return false;
                        head += (char)b;
                    }
                    if (!head.StartsWith("HTTP/1.1 200")) return false;
                }
                using (var tls = new SslStream(net, false))
                {
                    if (!tls.AuthenticateAsClientAsync(host, null, SslProtocols.Tls12, false).Wait(Left(end))) return false;
                    Write(tls, "GET " + path + " HTTP/1.1\r\nHost: " + host + "\r\nUser-Agent: curl/8\r\nAccept: */*\r\nConnection: close\r\n\r\n");
                    var room = new byte[16];
                    int n = tls.Read(room, 0, room.Length);
                    return n > 0 && Encoding.ASCII.GetString(room, 0, n).StartsWith("HTTP/");
                }
            }
            catch (AggregateException) { return false; }
            catch (AuthenticationException) { return false; }
            catch (IOException) { return false; }
            catch (SocketException) { return false; }
            catch (ObjectDisposedException) { return false; }
            catch (InvalidOperationException) { return false; }
            finally { if (client != null) client.Close(); }
        }
        static int Left(DateTime end) { return Math.Max(1, (int)(end - DateTime.UtcNow).TotalMilliseconds); }
        static void Write(Stream s, string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            s.Write(bytes, 0, bytes.Length);
            s.Flush();
        }
        static string Find(string text)
        {
            int at = text.IndexOf("\nip=", StringComparison.Ordinal);
            int end = at < 0 ? -1 : text.IndexOf('\n', at + 1);
            return end < 0 ? null : Normal(text.Substring(at + 4, end - at - 4));
        }
        /// One way to write each address, and nothing else.
        public static string Normal(string text)
        {
            IPAddress ip;
            return text != null && IPAddress.TryParse(text.Trim(), out ip) ? ip.ToString() : null;
        }

        /// TXT whoami.cloudflare of the class CH, over UDP.
        public static string AskUdp(int milliseconds)
        {
            try
            {
                using (var u = new UdpClient(AddressFamily.InterNetwork))
                {
                    u.Connect(IPAddress.Parse(One), 53);
                    var id = new byte[2];
                    new Random().NextBytes(id);
                    var q = new MemoryStream();
                    q.Write(new byte[] { id[0], id[1], 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, 0, 12);
                    foreach (var label in new[] { "whoami", "cloudflare" })
                    {
                        q.WriteByte((byte)label.Length);
                        q.Write(Encoding.ASCII.GetBytes(label), 0, label.Length);
                    }
                    q.Write(new byte[] { 0, 0, 16, 0, 3 }, 0, 5);
                    // A packet can get lost, above all the first one of a new way. Nobody tells that, so the
                    // question is asked again soon.
                    for (var end = DateTime.UtcNow.AddMilliseconds(milliseconds); DateTime.UtcNow < end;)
                    {
                        u.Send(q.ToArray(), (int)q.Length);
                        u.Client.ReceiveTimeout = Math.Min(400, Left(end));
                        IPEndPoint from = null;
                        byte[] answer;
                        try { answer = u.Receive(ref from); }
                        catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut) { continue; }
                        if (answer.Length > 2 && answer[0] == id[0] && answer[1] == id[1]) return ReadText(answer, (int)q.Length);
                    }
                    return null;
                }
            }
            catch (SocketException) { return null; }
        }
        /// The first text after the question.
        public static string ReadText(byte[] a, int at)
        {
            if (a.Length < 12 || (a[6] << 8 | a[7]) == 0) return null;
            while (at < a.Length && a[at] != 0 && (a[at] & 0xC0) != 0xC0) at += a[at] + 1;
            if (at >= a.Length) return null;
            at += (a[at] & 0xC0) == 0xC0 ? 2 : 1;
            at += 10;
            if (at >= a.Length || at + 1 + a[at] > a.Length) return null;
            return Normal(Encoding.ASCII.GetString(a, at + 1, a[at]).Trim('"'));
        }
    }
}
