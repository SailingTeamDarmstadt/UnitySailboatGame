using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SailSim.Protocol
{
    /// <summary>
    /// A minimal WebSocket server (RFC 6455) on a TcpListener: text messages only, no extensions, no TLS.
    /// All network I/O runs on background threads (one accept thread, a reader and a writer thread per
    /// connection). The main thread takes what arrived from <see cref="Incoming"/> and hands replies to
    /// <see cref="Send"/>, which only queues them.
    /// </summary>
    public sealed class WebSocketServer : IDisposable
    {
        public enum EventKind { Open, Message, Closed }

        public struct NetEvent
        {
            public EventKind kind;
            public int connection;
            public string text;
        }

        /// <summary>Largest message accepted from a client (an inline scenario is a few KB).</summary>
        public const int MaxMessageBytes = 16 * 1024 * 1024;

        public readonly ConcurrentQueue<NetEvent> Incoming = new ConcurrentQueue<NetEvent>();
        /// <summary>Set whenever something is queued in <see cref="Incoming"/> (lets an idle main thread wait for it).</summary>
        public readonly AutoResetEvent Signal = new AutoResetEvent(false);

        readonly string _host;
        readonly int _port;
        TcpListener _listener;
        Thread _acceptThread;
        volatile bool _running;
        int _nextId;
        readonly ConcurrentDictionary<int, Connection> _connections = new ConcurrentDictionary<int, Connection>();

        public WebSocketServer(string host, int port)
        {
            _host = host;
            _port = port;
        }

        public string Endpoint { get { return "ws://" + _host + ":" + _port; } }

        public void Start()
        {
            IPAddress address;
            if (!IPAddress.TryParse(_host, out address))
            {
                IPAddress[] all = Dns.GetHostAddresses(_host);
                address = all.Length > 0 ? all[0] : IPAddress.Loopback;
            }
            _listener = new TcpListener(address, _port);
            _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _listener.Start();
            _running = true;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "SailSim WS accept" };
            _acceptThread.Start();
        }

        public void Send(int connection, string text)
        {
            Connection c;
            if (_connections.TryGetValue(connection, out c)) c.QueueText(text);
        }

        /// <summary>Close a connection after everything queued so far has been sent.</summary>
        public void Close(int connection, ushort code = 1000, string reason = "")
        {
            Connection c;
            if (_connections.TryGetValue(connection, out c)) c.QueueClose(code, reason);
        }

        public void Dispose()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch (Exception) { }
            foreach (var kv in _connections) kv.Value.Abort();
            _connections.Clear();
        }

        void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch (Exception)
                {
                    if (!_running) return;
                    Thread.Sleep(50);
                    continue;
                }
                int id = Interlocked.Increment(ref _nextId);
                var c = new Connection(this, id, client);
                _connections[id] = c;
                c.Start();
            }
        }

        void Post(EventKind kind, int connection, string text)
        {
            Incoming.Enqueue(new NetEvent { kind = kind, connection = connection, text = text });
            Signal.Set();
        }

        void Forget(int id)
        {
            Connection c;
            _connections.TryRemove(id, out c);
        }

        // ------------------------------------------------------------------ one connection

        sealed class Connection
        {
            readonly WebSocketServer _server;
            readonly int _id;
            readonly TcpClient _client;
            NetworkStream _stream;
            readonly BlockingCollection<byte[]> _out = new BlockingCollection<byte[]>();
            volatile bool _closing;
            int _closedPosted;

            public Connection(WebSocketServer server, int id, TcpClient client)
            {
                _server = server;
                _id = id;
                _client = client;
            }

            public void Start()
            {
                new Thread(ReadLoop) { IsBackground = true, Name = "SailSim WS read " + _id }.Start();
            }

            public void QueueText(string text)
            {
                if (_closing) return;
                try { _out.Add(Frame(0x1, Encoding.UTF8.GetBytes(text))); }
                catch (InvalidOperationException) { }
            }

            public void QueueClose(ushort code, string reason)
            {
                if (_closing) return;
                byte[] r = Encoding.UTF8.GetBytes(reason ?? "");
                byte[] payload = new byte[2 + r.Length];
                payload[0] = (byte)(code >> 8);
                payload[1] = (byte)(code & 0xff);
                Array.Copy(r, 0, payload, 2, r.Length);
                try
                {
                    _out.Add(Frame(0x8, payload));
                    _out.CompleteAdding();
                }
                catch (InvalidOperationException) { }
                _closing = true;
            }

            public void Abort()
            {
                _closing = true;
                try { _out.CompleteAdding(); } catch (Exception) { }
                try { _client.Close(); } catch (Exception) { }
            }

            void PostClosed()
            {
                if (Interlocked.Exchange(ref _closedPosted, 1) == 0)
                {
                    _server.Forget(_id);
                    _server.Post(EventKind.Closed, _id, null);
                }
            }

            static byte[] Frame(int opcode, byte[] payload)
            {
                int n = payload.Length;
                int header = n < 126 ? 2 : n <= 0xffff ? 4 : 10;
                byte[] f = new byte[header + n];
                f[0] = (byte)(0x80 | opcode);
                if (n < 126) f[1] = (byte)n;
                else if (n <= 0xffff)
                {
                    f[1] = 126;
                    f[2] = (byte)(n >> 8);
                    f[3] = (byte)n;
                }
                else
                {
                    f[1] = 127;
                    ulong len = (ulong)n;
                    for (int i = 0; i < 8; i++) f[2 + i] = (byte)(len >> (56 - 8 * i));
                }
                Buffer.BlockCopy(payload, 0, f, header, n);
                return f;
            }

            void ReadLoop()
            {
                try
                {
                    _client.NoDelay = true;
                    _stream = _client.GetStream();
                    if (!Handshake()) { _client.Close(); _server.Forget(_id); return; }
                    new Thread(WriteLoop) { IsBackground = true, Name = "SailSim WS write " + _id }.Start();
                    _server.Post(EventKind.Open, _id, null);

                    var message = new MemoryStream();
                    bool inMessage = false;
                    while (true)
                    {
                        int b0 = ReadByte(), b1 = ReadByte();
                        bool fin = (b0 & 0x80) != 0;
                        int opcode = b0 & 0x0f;
                        bool masked = (b1 & 0x80) != 0;
                        long len = b1 & 0x7f;
                        if (len == 126) len = (ReadByte() << 8) | ReadByte();
                        else if (len == 127)
                        {
                            len = 0;
                            for (int i = 0; i < 8; i++) len = (len << 8) | (uint)ReadByte();
                        }
                        if (!masked) { Fail(1002, "client frames must be masked"); return; }
                        if (len < 0 || len > MaxMessageBytes || message.Length + len > MaxMessageBytes)
                        {
                            Fail(1009, "message too big");
                            return;
                        }
                        byte[] mask = ReadExact(4);
                        byte[] payload = ReadExact((int)len);
                        for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];

                        switch (opcode)
                        {
                            case 0x0:   // continuation
                                if (!inMessage) { Fail(1002, "unexpected continuation frame"); return; }
                                message.Write(payload, 0, payload.Length);
                                break;
                            case 0x1:   // text
                            case 0x2:   // binary: read as UTF-8 text too
                                if (inMessage) { Fail(1002, "new message inside a fragmented one"); return; }
                                message.SetLength(0);
                                message.Write(payload, 0, payload.Length);
                                inMessage = true;
                                break;
                            case 0x8:   // close
                                if (!_closing)
                                {
                                    ushort code = payload.Length >= 2 ? (ushort)((payload[0] << 8) | payload[1]) : (ushort)1000;
                                    QueueClose(code, "");
                                }
                                PostClosed();
                                return;
                            case 0x9:   // ping
                                try { _out.Add(Frame(0xA, payload)); } catch (InvalidOperationException) { }
                                continue;
                            case 0xA:   // pong
                                continue;
                            default:
                                Fail(1002, "unknown opcode " + opcode);
                                return;
                        }
                        if (fin && inMessage)
                        {
                            inMessage = false;
                            string text;
                            try { text = new UTF8Encoding(false, true).GetString(message.GetBuffer(), 0, (int)message.Length); }
                            catch (Exception) { Fail(1007, "message is not UTF-8"); return; }
                            _server.Post(EventKind.Message, _id, text);
                        }
                    }
                }
                catch (Exception)
                {
                    // connection lost
                }
                finally
                {
                    Abort();
                    PostClosed();
                }
            }

            void Fail(ushort code, string reason)
            {
                QueueClose(code, reason);
                PostClosed();
            }

            void WriteLoop()
            {
                try
                {
                    foreach (byte[] frame in _out.GetConsumingEnumerable())
                    {
                        _stream.Write(frame, 0, frame.Length);
                        if ((frame[0] & 0x0f) == 0x8) break;
                    }
                    _stream.Flush();
                    // give the client a moment to read the close frame, then drop the socket
                    Thread.Sleep(50);
                }
                catch (Exception) { }
                finally
                {
                    try { _client.Close(); } catch (Exception) { }
                    PostClosed();
                }
            }

            int ReadByte()
            {
                int b = _stream.ReadByte();
                if (b < 0) throw new IOException("connection closed");
                return b;
            }

            byte[] ReadExact(int n)
            {
                byte[] buf = new byte[n];
                int got = 0;
                while (got < n)
                {
                    int r = _stream.Read(buf, got, n - got);
                    if (r <= 0) throw new IOException("connection closed");
                    got += r;
                }
                return buf;
            }

            bool Handshake()
            {
                // read the HTTP request header (up to 16 KB)
                var sb = new StringBuilder();
                while (sb.Length < 16384)
                {
                    sb.Append((char)ReadByte());
                    int n = sb.Length;
                    if (n >= 4 && sb[n - 4] == '\r' && sb[n - 3] == '\n' && sb[n - 2] == '\r' && sb[n - 1] == '\n') break;
                }
                string[] lines = sb.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
                string key = null;
                bool upgrade = false;
                bool get = lines.Length > 0 && lines[0].StartsWith("GET ", StringComparison.Ordinal);
                for (int i = 1; i < lines.Length; i++)
                {
                    int colon = lines[i].IndexOf(':');
                    if (colon <= 0) continue;
                    string name = lines[i].Substring(0, colon).Trim().ToLowerInvariant();
                    string value = lines[i].Substring(colon + 1).Trim();
                    if (name == "sec-websocket-key") key = value;
                    if (name == "upgrade" && value.ToLowerInvariant().Contains("websocket")) upgrade = true;
                }
                if (!get || !upgrade || string.IsNullOrEmpty(key))
                {
                    byte[] bad = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 400 Bad Request\r\nContent-Type: text/plain\r\nConnection: close\r\n\r\n" +
                        "SailSim simulator protocol: connect with a WebSocket client.\r\n");
                    _stream.Write(bad, 0, bad.Length);
                    return false;
                }
                string accept;
                using (SHA1 sha = SHA1.Create())
                    accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                byte[] ok = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                    "Sec-WebSocket-Accept: " + accept + "\r\n\r\n");
                _stream.Write(ok, 0, ok.Length);
                return true;
            }
        }
    }
}
