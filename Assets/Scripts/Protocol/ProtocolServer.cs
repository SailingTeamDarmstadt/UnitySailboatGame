using System;
using System.IO;
using UnityEngine;

namespace SailSim.Protocol
{
    /// <summary>
    /// The simulator protocol server (docs/sim_protocol.md in sailboat-simulator): a WebSocket server
    /// inside the game, only when the command line asks for it, so the game is unchanged without it.
    ///
    ///   -sailsim-server                  ws://127.0.0.1:8765
    ///   -sailsim-server 9000             ws://127.0.0.1:9000
    ///   -sailsim-server 0.0.0.0:9000     every interface, port 9000
    ///
    /// One client at a time (one connection = one session); another one is refused while it lasts.
    /// Lives across scene reloads (a load rebuilds the scene).
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public class ProtocolServer : MonoBehaviour
    {
        public const string ServerArg = "-sailsim-server";
        public const string DefaultHost = "127.0.0.1";
        public const int DefaultPort = 8765;
#if UNITY_EDITOR
        /// <summary>Editor: start the server on the next play without the command-line flag (menu, batch runner).</summary>
        public const string EditorSessionKey = "SailSim.Protocol.Enabled";
#endif

        public static ProtocolServer Instance { get; private set; }

        WebSocketServer _ws;
        ProtocolSession _session;
        int _sessionConn = -1;

        static string s_version;

        /// <summary>For hello: the git commit in the editor, the build's version and id in a player.</summary>
        public static string SimulatorVersion
        {
            get
            {
                if (s_version == null) s_version = FindVersion();
                return s_version;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void StartIfAsked()
        {
            // a browser can neither listen on a socket nor pass command-line flags
#if !UNITY_WEBGL || UNITY_EDITOR
            string host = DefaultHost;
            int port = DefaultPort;
            bool on = false;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] != ServerArg) continue;
                on = true;
                if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                    ParseEndpoint(args[i + 1], ref host, ref port);
            }
#if UNITY_EDITOR
            if (UnityEditor.SessionState.GetBool(EditorSessionKey, false)) on = true;
#endif
            if (!on || Instance != null) return;
            var go = new GameObject("Protocol server");
            DontDestroyOnLoad(go);
            var server = go.AddComponent<ProtocolServer>();
            server.Begin(host, port);
#endif
        }

        static void ParseEndpoint(string value, ref string host, ref int port)
        {
            int colon = value.LastIndexOf(':');
            string p = colon >= 0 ? value.Substring(colon + 1) : value;
            if (colon > 0) host = value.Substring(0, colon);
            int parsed;
            if (int.TryParse(p, out parsed) && parsed > 0 && parsed < 65536) port = parsed;
            else Debug.LogWarning("SailSim: bad " + ServerArg + " value '" + value + "' (use PORT or HOST:PORT)");
        }

        void Begin(string host, int port)
        {
            Instance = this;
            Application.runInBackground = true;
            var start = gameObject.AddComponent<TickStart>();
            var end = gameObject.AddComponent<TickEnd>();
            gameObject.AddComponent<PhysicsStep>();
            start.Tick = () => { if (_session != null) _session.OnTickStart(); };
            end.Tick = () => { if (_session != null) _session.OnTickEnd(); };
            _ws = new WebSocketServer(host, port);
            try
            {
                _ws.Start();
                Debug.Log("SAILSIM protocol server listening on " + _ws.Endpoint + " (protocol " + ProtocolSession.Version +
                          ", simulator " + SimulatorVersion + ", cameras " + (ProtocolCameras.Available ? "on" : "off") + ")");
            }
            catch (Exception e)
            {
                Debug.LogError("SAILSIM protocol server could not listen on " + _ws.Endpoint + ": " + e.Message);
                _ws = null;
            }
        }

        void Update()
        {
            if (_ws == null) return;
            WebSocketServer.NetEvent ev;
            while (_ws.Incoming.TryDequeue(out ev))
            {
                switch (ev.kind)
                {
                    case WebSocketServer.EventKind.Open:
                        if (_session != null && !_session.Closed)
                        {
                            _ws.Send(ev.connection, new JsonObject().Add("type", "error").Add("code", "unsupported")
                                .Add("message", "another client has a session with this simulator; one at a time").ToString());
                            _ws.Close(ev.connection, 1013, "busy");
                            break;
                        }
                        EndSession();
                        _session = new ProtocolSession(this, ev.connection);
                        _sessionConn = ev.connection;
                        Debug.Log("SAILSIM protocol: client " + ev.connection + " connected");
                        break;
                    case WebSocketServer.EventKind.Message:
                        if (_session != null && ev.connection == _sessionConn) _session.OnText(ev.text);
                        break;
                    case WebSocketServer.EventKind.Closed:
                        if (ev.connection == _sessionConn)
                        {
                            Debug.Log("SAILSIM protocol: client " + ev.connection + " disconnected");
                            EndSession();
                        }
                        break;
                }
            }
            if (_session != null)
            {
                _session.Update();
                // a frozen lockstep world with nothing to do: wait for the next message instead of spinning
                if (_session.FrozenLockstep && _session.Idle && _ws.Incoming.IsEmpty) _ws.Signal.WaitOne(10);
            }
        }

        void EndSession()
        {
            if (_session == null) return;
            _session.Dispose();
            _session = null;
            _sessionConn = -1;
        }

        public void Send(int connection, string text)
        {
            if (_ws != null) _ws.Send(connection, text);
        }

        public void CloseConnection(int connection, ushort code)
        {
            if (_ws != null) _ws.Close(connection, code);
        }

        void OnDestroy()
        {
            EndSession();
            if (_ws != null) _ws.Dispose();
            _ws = null;
            if (Instance == this) Instance = null;
        }

        void OnApplicationQuit()
        {
            if (_ws != null) _ws.Dispose();
            _ws = null;
        }

        static string FindVersion()
        {
            try
            {
                string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
                string head = Path.Combine(root, ".git", "HEAD");
                if (File.Exists(head))
                {
                    string h = File.ReadAllText(head).Trim();
                    if (h.StartsWith("ref: ", StringComparison.Ordinal))
                    {
                        string refPath = Path.Combine(root, ".git", h.Substring(5).Trim());
                        if (File.Exists(refPath)) h = File.ReadAllText(refPath).Trim();
                        else
                        {
                            string packed = Path.Combine(root, ".git", "packed-refs");
                            h = null;
                            if (File.Exists(packed))
                                foreach (string line in File.ReadAllLines(packed))
                                    if (line.EndsWith(" " + File.ReadAllText(head).Trim().Substring(5).Trim(), StringComparison.Ordinal))
                                        h = line.Substring(0, line.IndexOf(' '));
                        }
                    }
                    if (!string.IsNullOrEmpty(h) && h.Length >= 7) return h.Substring(0, 7);
                }
            }
            catch (Exception) { }
            string v = Application.version;
            string guid = Application.isEditor ? "editor" : Application.buildGUID;
            return (string.IsNullOrEmpty(v) ? "0" : v) + "+" + (string.IsNullOrEmpty(guid) ? "unknown" : guid);
        }
    }
}
