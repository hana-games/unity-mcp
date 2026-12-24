using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Networking.PlayerConnection;
using UnityEditorInternal;
using UnityEngine;

namespace MCPForUnity.Editor.Tools.Player
{
    /// <summary>
    /// The game outside the editor: finds a running development build on this computer, on a phone or on the network, points the
    /// profiler, the memory snapshots and the Frame Debugger at it, and reads what it logs.
    /// </summary>
    [McpForUnityTool("debug_player", AutoRegister = false, Group = "profiling")]
    public static class DebugPlayer
    {
        private const int EditorId = -1, DefaultLines = 50, MaxLines = 500, LongestText = 1500;
        private const double ConnectSeconds = 8, StartSeconds = 12;
        private const string StartedKey = "MCPForUnity.DebugPlayer.Started", ConnectedKey = "MCPForUnity.DebugPlayer.Connected";
        private const string Actions = "list, connect, disconnect, status, log, start, stop";

        [InitializeOnLoadMethod]
        private static void Resume()
        {
            if (SessionState.GetBool(ConnectedKey, false))
                PlayerLog.Listen();
        }

        public static async Task<object> HandleCommand(JObject @params)
        {
            var p = new ToolParams(@params ?? new JObject());
            switch (p.Get("action")?.ToLowerInvariant())
            {
                case "list": return new SuccessResponse($"{Players().Count} player(s) found.", new { players = Players().Select(Row), connected = Connected() });
                case "connect": return await ConnectAsync(p);
                case "disconnect": return Disconnect();
                case "status": return new SuccessResponse(Connected() == null ? "No player connected." : "Connected.", Status());
                case "log": return Log(p);
                case "start": return await StartAsync(p);
                case "stop": return Stop();
                default: return new ErrorResponse($"'action' must be one of: {Actions}.");
            }
        }

        private static List<int> Players() => ProfilerDriver.GetAvailableProfilers()
            .Where(id => id > 0 && ProfilerDriver.IsIdentifierConnectable(id) && !IsAnEditor(id)).ToList();

        /// <summary>Other open editors answer on the same network: they belong to someone else's work.</summary>
        private static bool IsAnEditor(int id)
        {
            string name = ProfilerDriver.GetConnectionIdentifier(id) ?? "";
            return name.StartsWith("Editor", StringComparison.OrdinalIgnoreCase) || name.IndexOf("Editor(", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static object Row(int id) => new { id, name = ProfilerDriver.GetConnectionIdentifier(id) };

        private static object Connected() => ProfilerDriver.connectedProfiler > 0 ? Row(ProfilerDriver.connectedProfiler) : null;

        private static object Status() => new
        {
            connected = Connected(),
            log_connections = EditorConnection.instance.ConnectedPlayers.Select(c => new { id = c.playerId, name = c.name }),
            recording = ProfilerDriver.enabled,
            last_frame = ProfilerDriver.lastFrameIndex,
            log_problems = PlayerLog.Problems,
            started_here = Started() != null,
        };

        private static async Task<object> ConnectAsync(ToolParams p)
        {
            string address = p.Get("address");
            PlayerLog.Listen();
            if (!string.IsNullOrEmpty(address))
                ProfilerDriver.DirectIPConnect(address);
            else
            {
                string wanted = p.Get("player");
                await EditorWait.UntilAsync(() => Players().Count > 0, ConnectSeconds);
                var found = Players().Where(id => string.IsNullOrEmpty(wanted) || id.ToString() == wanted
                    || (ProfilerDriver.GetConnectionIdentifier(id) ?? "").IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (found.Count != 1)
                    return new ErrorResponse(found.Count == 0
                        ? "No such player answers. It must be a development build, running, on this network or over USB; 'address' reaches one by its IP."
                        : "Several players answer: say which with 'player'.", new { players = Players().Select(Row) });
                ProfilerDriver.connectedProfiler = found[0];
            }

            if (!await EditorWait.UntilAsync(() => ProfilerDriver.connectedProfiler > 0, ConnectSeconds))
                return new ErrorResponse($"The player did not accept the connection within {ConnectSeconds} seconds.");
            SessionState.SetBool(ConnectedKey, true);
            ProfilerDriver.ClearAllFrames();
            ProfilerDriver.profileEditor = false;
            ProfilerDriver.enabled = true;
            bool frames = await EditorWait.UntilAsync(() => ProfilerDriver.lastFrameIndex >= 0, ConnectSeconds);
            return new SuccessResponse(frames
                ? "Connected: the profiler, the memory snapshots and the Frame Debugger now read this player."
                : "Connected, but no frame arrived yet: the player may be paused in the background.", Status());
        }

        private static object Disconnect()
        {
            object was = Connected();
            if (FrameDebugger.enabled)
                Profiler.FrameDebuggerOps.Disable(new JObject());
            ProfilerDriver.enabled = false;
            ProfilerDriver.connectedProfiler = EditorId;
            PlayerLog.Forget();
            SessionState.EraseBool(ConnectedKey);
            return new SuccessResponse(was == null ? "No player was connected." : "Disconnected: the profiler reads this editor again.", new { was });
        }

        private static object Log(ToolParams p)
        {
            int most = Mathf.Clamp(p.GetInt("count") ?? DefaultLines, 1, MaxLines);
            if (p.Get("source") == "file")
                return LogFile(most, p.Get("filter_text"));
            if (!SessionState.GetBool(ConnectedKey, false))
                return new ErrorResponse("No player connected. The last run of a build made here can still be read with source=file.");
            var lines = PlayerLog.Read(p.GetInt("after") ?? 0, p.GetBool("problems_only"), p.Get("filter_text"));
            var shown = lines.Skip(Math.Max(0, lines.Count - most)).ToList();
            if (p.GetBool("clear"))
                PlayerLog.Clear();
            return new SuccessResponse($"{lines.Count} line(s), {lines.Count(l => l.IsProblem)} of them problems.", new
            {
                lines = shown.Select(l => new { number = l.Number, type = l.Type.ToString(), text = Cut(l.Text) }),
                left_out = lines.Count - shown.Count,
            });
        }

        /// <summary>The log a PC build of this project leaves on this computer: what is left to read after a crash.</summary>
        private static object LogFile(int most, string containing)
        {
            string path = Path.Combine(Application.persistentDataPath, "Player.log");
#if UNITY_EDITOR_OSX
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Library/Logs", Application.companyName, Application.productName, "Player.log");
#elif UNITY_EDITOR_LINUX
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), ".config/unity3d", Application.companyName, Application.productName, "Player.log");
#endif
            if (!File.Exists(path))
                return new ErrorResponse($"No build of this project has written a log here ({path}).");
            var all = new List<string>();
            using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                while (reader.ReadLine() is string line)
                    if (string.IsNullOrEmpty(containing) || line.IndexOf(containing, StringComparison.OrdinalIgnoreCase) >= 0)
                        all.Add(line);
            return new SuccessResponse($"{all.Count} line(s), the last ones shown.", new
            {
                path, written = File.GetLastWriteTimeUtc(path).ToString("o"), lines = all.Skip(Math.Max(0, all.Count - most)).Select(Cut).ToList(),
            });
        }

        /// <summary>Starts a build made for this computer and connects to it.</summary>
        private static async Task<object> StartAsync(ToolParams p)
        {
            string path = p.Get("path");
            if (string.IsNullOrEmpty(path))
                return new ErrorResponse("'path' must be the build to start: manage_build makes one with the development option.");
            path = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(Path.GetDirectoryName(Application.dataPath), path));
            if (path.EndsWith(".app") && Directory.Exists(Path.Combine(path, "Contents/MacOS")))
                path = Directory.GetFiles(Path.Combine(path, "Contents/MacOS")).FirstOrDefault() ?? path;
            if (!File.Exists(path) || !Directory.Exists(DataFolder(path)))
                return new ErrorResponse($"Not a Unity build for this computer: {path}");
            if (!IsOurs(path))
                return new ErrorResponse("Only a build of this project is started: one in the project's folder, or where Unity last built it.");
            if (Started() != null)
                return new ErrorResponse("A build started here is still running: stop it first.");

            var before = new HashSet<int>(Players());
            using (var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) }))
                SessionState.SetString(StartedKey, $"{process.Id}|{process.StartTime.ToUniversalTime().Ticks}");
            int found = 0;
            bool answered = await EditorWait.UntilAsync(() => (found = Players().FirstOrDefault(id => !before.Contains(id))) != 0 || Started() == null, StartSeconds);
            if (Started() == null)
                return new ErrorResponse("The build closed as soon as it started: read its log with action=log source=file.");
            if (!answered || found == 0)
                return new SuccessResponse("The build started but does not answer yet: call action=connect in a moment. If it never does, it was not built with the development option.",
                    new { started_here = true });
            return await ConnectAsync(new ToolParams(new JObject { ["player"] = found.ToString() }));
        }

        /// <summary>An agent can start what this project built, not any program of the computer.</summary>
        internal static bool IsOurs(string path)
        {
            var folders = new List<string> { Path.GetDirectoryName(Application.dataPath) };
            string built = EditorUserBuildSettings.GetBuildLocation(EditorUserBuildSettings.activeBuildTarget);
            if (!string.IsNullOrEmpty(built))
                folders.Add(built.EndsWith(".app") ? built : Path.GetDirectoryName(Path.GetFullPath(built)));
            return folders.Any(folder => path.Replace('\\', '/').StartsWith(Path.GetFullPath(folder).Replace('\\', '/').TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
        }

        private static string DataFolder(string path)
        {
#if UNITY_EDITOR_OSX
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path), "../Resources/Data"));
#else
            return Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + "_Data");
#endif
        }

        private static object Stop()
        {
            var process = Started();
            if (process == null)
                return new ErrorResponse("No build started here is running. A build started by someone else is theirs to close.");
            Disconnect();
            using (process)
                if (!process.CloseMainWindow() || !process.WaitForExit(5000))
                    process.Kill();
            SessionState.EraseString(StartedKey);
            return new SuccessResponse("The build is closed.");
        }

        /// <summary>The build started here, told apart from another program that would have received its number since.</summary>
        private static Process Started()
        {
            string[] saved = SessionState.GetString(StartedKey, "").Split('|');
            if (saved.Length != 2)
                return null;
            try
            {
                var process = Process.GetProcessById(int.Parse(saved[0]));
                return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == long.Parse(saved[1]) ? process : null;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                return null;
            }
        }

        private static string Cut(string text) => text.Length <= LongestText ? text : text.Substring(0, LongestText) + "...";
    }
}
