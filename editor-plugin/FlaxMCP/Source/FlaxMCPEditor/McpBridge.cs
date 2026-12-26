using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FlaxEngine;
using Newtonsoft.Json.Linq;
using Debug = FlaxEngine.Debug;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Error reported to the MCP client as a command failure.
    /// </summary>
    public sealed class McpException : Exception
    {
        /// <inheritdoc />
        public McpException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// Result returned by a handler when the operation continues asynchronously.
    /// The wait function runs on the HTTP thread (not the main thread) and may use RunOnMain for short queries.
    /// </summary>
    public sealed class PendingResult
    {
        /// <summary>Wait completion and build the final result.</summary>
        public Func<object> Wait;
    }

    /// <summary>
    /// Minimal HTTP/1.1 server on 127.0.0.1 that bridges MCP commands to the Flax main thread.
    /// Uses raw TcpListener to avoid HttpListener URL ACL requirements on Windows.
    /// </summary>
    public sealed class McpBridge
    {
        private TcpListener _listener;
        private Thread _thread;
        private volatile bool _running;
        private string _token;
        private readonly Dictionary<string, Func<JObject, object>> _commands = new Dictionary<string, Func<JObject, object>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The TCP port actually bound (0 if not running).</summary>
        public int Port { get; private set; }

        /// <summary>Default port used when FLAX_MCP_PORT is not set.</summary>
        public const int DefaultPort = 8765;

        /// <summary>
        /// Creates the bridge and registers all command handlers.
        /// </summary>
        public McpBridge()
        {
            ProjectHandlers.Register(this);
            SceneHandlers.Register(this);
            ActorHandlers.Register(this);
            ComponentHandlers.Register(this);
            AssetHandlers.Register(this);
            ScriptHandlers.Register(this);
            EditorHandlers.Register(this);
            PhysicsHandlers.Register(this);
            BuildHandlers.Register(this);
            ApiHandlers.Register(this);
            CodeHandlers.Register(this);
            SubsystemHandlers.Register(this);
            MaterialHandlers.Register(this);
            VisjectHandlers.Register(this);
            RigHandlers.Register(this);
            WorldHandlers.Register(this);
            ServerHandlers.Register(this);
        }

        /// <summary>
        /// Registers a command handler. Handler runs on the main thread.
        /// </summary>
        public void Register(string name, Func<JObject, object> handler)
        {
            _commands[name] = handler;
        }

        /// <summary>
        /// Starts the HTTP server. Tries the configured port then the next 9 ports.
        /// </summary>
        public void Start()
        {
            _token = Environment.GetEnvironmentVariable("FLAX_MCP_TOKEN");
            int port = DefaultPort;
            var env = Environment.GetEnvironmentVariable("FLAX_MCP_PORT");
            if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var p) && p > 0 && p < 65536)
                port = p;

            for (int i = 0; i < 10; i++)
            {
                try
                {
                    var listener = new TcpListener(IPAddress.Loopback, port + i);
                    listener.Start();
                    _listener = listener;
                    Port = port + i;
                    break;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[FlaxMCP] Port {port + i} unavailable: {ex.Message}");
                }
            }
            if (_listener == null)
            {
                Debug.LogError("[FlaxMCP] Could not bind any port for the HTTP bridge.");
                return;
            }

            WritePortFile();
            _running = true;
            _thread = new Thread(ListenLoop) { IsBackground = true, Name = "FlaxMCP HTTP" };
            _thread.Start();
        }

        /// <summary>
        /// Stops the server and removes the port discovery file.
        /// </summary>
        public void Stop()
        {
            _running = false;
            try { _listener?.Stop(); } catch { }
            _listener = null;
            Port = 0;
            try
            {
                var path = PortFilePath;
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }

        private static string PortFilePath => StringUtils.CombinePaths(Globals.ProjectCacheFolder, "flax-mcp.json");

        private void WritePortFile()
        {
            try
            {
                var obj = new JObject
                {
                    ["port"] = Port,
                    ["project"] = Globals.ProjectFolder,
                    ["projectName"] = FlaxEditor.Editor.Instance?.GameProject?.Name,
                    ["pid"] = Process.GetCurrentProcess().Id,
                    ["pluginVersion"] = "1.0",
                    ["startedAtUtc"] = DateTime.UtcNow.ToString("o"),
                };
                Directory.CreateDirectory(Globals.ProjectCacheFolder);
                File.WriteAllText(PortFilePath, obj.ToString());
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[FlaxMCP] Could not write port file: {ex.Message}");
            }
        }

        private void ListenLoop()
        {
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch
                {
                    break;
                }
                Task.Run(() => HandleClient(client));
            }
        }

        private void HandleClient(TcpClient client)
        {
            try
            {
                using (client)
                using (var stream = client.GetStream())
                {
                    client.ReceiveTimeout = 30000;
                    client.SendTimeout = 30000;

                    var header = ReadHeader(stream);
                    if (header == null)
                        return;
                    var lines = header.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    var requestLine = lines[0].Split(' ');
                    if (requestLine.Length < 2)
                    {
                        Respond(stream, 400, ErrorJson("Malformed request line"));
                        return;
                    }
                    var method = requestLine[0];
                    var path = requestLine[1];

                    int contentLength = 0;
                    string token = null;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        var idx = lines[i].IndexOf(':');
                        if (idx <= 0) continue;
                        var name = lines[i].Substring(0, idx).Trim().ToLowerInvariant();
                        var value = lines[i].Substring(idx + 1).Trim();
                        if (name == "content-length") int.TryParse(value, out contentLength);
                        else if (name == "x-mcp-token") token = value;
                        else if (name == "authorization" && value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = value.Substring(7).Trim();
                    }

                    if (!string.IsNullOrEmpty(_token) && !string.Equals(token, _token, StringComparison.Ordinal))
                    {
                        Respond(stream, 401, ErrorJson("Invalid or missing token (FLAX_MCP_TOKEN)"));
                        return;
                    }

                    var body = contentLength > 0 ? ReadBody(stream, contentLength) : string.Empty;

                    if (method == "GET" && (path == "/ping" || path == "/"))
                    {
                        Respond(stream, 200, PingJson());
                        return;
                    }
                    if (method == "GET" && path == "/commands")
                    {
                        var names = new JArray();
                        foreach (var key in _commands.Keys) names.Add(key);
                        Respond(stream, 200, new JObject { ["ok"] = true, ["result"] = names }.ToString());
                        return;
                    }
                    if (method == "POST" && path == "/command")
                    {
                        var sw = Stopwatch.StartNew();
                        JObject req;
                        try { req = JObject.Parse(body); }
                        catch (Exception ex)
                        {
                            Respond(stream, 400, ErrorJson($"Invalid JSON body: {ex.Message}"));
                            return;
                        }
                        var command = req["command"]?.Value<string>();
                        var args = req["params"] as JObject ?? new JObject();
                        JObject response;
                        try
                        {
                            var result = Execute(command, args);
                            response = new JObject
                            {
                                ["ok"] = true,
                                ["command"] = command,
                                ["result"] = JsonHelper.ToJson(result),
                                ["elapsedMs"] = sw.ElapsedMilliseconds,
                            };
                        }
                        catch (Exception ex)
                        {
                            var err = Unwrap(ex);
                            response = new JObject
                            {
                                ["ok"] = false,
                                ["command"] = command,
                                ["error"] = err.Message,
                                ["stack"] = err.StackTrace,
                                ["elapsedMs"] = sw.ElapsedMilliseconds,
                            };
                        }
                        Respond(stream, 200, response.ToString());
                        return;
                    }

                    Respond(stream, 404, ErrorJson($"Unknown route: {method} {path}"));
                }
            }
            catch
            {
                // Connection aborted; nothing to do.
            }
        }

        private object Execute(string command, JObject args)
        {
            if (string.IsNullOrEmpty(command))
                throw new McpException("Missing 'command' field.");
            if (!_commands.TryGetValue(command, out var handler))
                throw new McpException($"Unknown command '{command}'. Use GET /commands to list available commands.");

            var result = RunOnMain(() => handler(args), 30000);
            if (result is PendingResult pending)
                result = pending.Wait();
            return result;
        }

        /// <summary>
        /// Runs a function on the Flax main thread and waits for its result.
        /// </summary>
        public static object RunOnMain(Func<object> func, int timeoutMs = 15000)
        {
            var task = Task.Factory.StartNew(func, CancellationToken.None, TaskCreationOptions.None, Scripting.MainThreadScheduler);
            if (!task.Wait(timeoutMs))
                throw new McpException($"Timeout after {timeoutMs}ms waiting for the editor main thread (busy or modal dialog?).");
            return task.Result;
        }

        private static Exception Unwrap(Exception ex)
        {
            while (ex is AggregateException agg && agg.InnerException != null)
                ex = agg.InnerException;
            return ex;
        }

        private static string PingJson()
        {
            var editor = FlaxEditor.Editor.Instance;
            var result = new JObject
            {
                ["plugin"] = "FlaxMCP",
                ["pluginVersion"] = "1.0",
                ["project"] = Globals.ProjectFolder,
                ["projectName"] = editor?.GameProject?.Name,
                ["engineVersion"] = Globals.EngineVersion,
                ["engineBuild"] = Globals.EngineBuildNumber,
                ["isPlayMode"] = FlaxEditor.Editor.IsPlayMode,
                ["isEditorInitialized"] = editor?.IsInitialized ?? false,
            };
            return new JObject { ["ok"] = true, ["result"] = result }.ToString();
        }

        private static string ErrorJson(string message)
        {
            return new JObject { ["ok"] = false, ["error"] = message }.ToString();
        }

        private static string ReadHeader(NetworkStream stream)
        {
            var sb = new StringBuilder();
            var buf = new byte[1];
            int matched = 0;
            var terminator = "\r\n\r\n";
            while (matched < 4)
            {
                int n = stream.Read(buf, 0, 1);
                if (n <= 0) return null;
                sb.Append((char)buf[0]);
                if ((char)buf[0] == terminator[matched]) matched++;
                else matched = buf[0] == '\r' ? 1 : 0;
                if (sb.Length > 65536) return null;
            }
            return sb.ToString(0, sb.Length - 4);
        }

        private static string ReadBody(NetworkStream stream, int length)
        {
            if (length > 64 * 1024 * 1024)
                throw new McpException("Request body too large.");
            var buffer = new byte[length];
            int read = 0;
            while (read < length)
            {
                int n = stream.Read(buffer, read, length - read);
                if (n <= 0) break;
                read += n;
            }
            return Encoding.UTF8.GetString(buffer, 0, read);
        }

        private static void Respond(NetworkStream stream, int status, string json)
        {
            var statusText = status == 200 ? "OK" : status == 400 ? "Bad Request" : status == 401 ? "Unauthorized" : status == 404 ? "Not Found" : "Internal Server Error";
            var payload = Encoding.UTF8.GetBytes(json);
            var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {statusText}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
            stream.Write(header, 0, header.Length);
            stream.Write(payload, 0, payload.Length);
            stream.Flush();
        }
    }
}