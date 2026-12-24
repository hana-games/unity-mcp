using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MCPForUnity.Editor.Tools.Player
{
    /// <summary>
    /// Makes a build of this computer call this editor, instead of waiting to be found: at once, and also where the ports players
    /// are found on are reserved. The build's own settings are put back when this is disposed.
    /// </summary>
    internal sealed class PlayerCall : IDisposable
    {
        private const string Mode = "player-connection-mode=", Host = "player-connection-ip=", Editor = "player-connection-guid=";
        private static readonly Regex Own = new Regex(@"\[Guid\] (?<id>\d+) \[EditorId\] \k<id> ");
        private readonly string _file, _before;

        private PlayerCall(string file, string before)
        {
            _file = file;
            _before = before;
        }

        /// <summary>Only a development build has a connection to set.</summary>
        internal static bool IsDevelopment(string dataFolder) => Read(dataFolder)?.Contains(Mode) == true;

        /// <summary>Null when this editor's number is not known: the build is then looked for on the network, as Unity does.</summary>
        internal static PlayerCall Prepare(string dataFolder)
        {
            string before = Read(dataFolder), editor = EditorNumber();
            // Changing a file inside a macOS application would break its signature.
            if (before == null || editor == null || Application.platform == RuntimePlatform.OSXEditor)
                return null;
            var call = new PlayerCall(Settings(dataFolder), before);
            var lines = before.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && !l.StartsWith(Mode) && !l.StartsWith(Host) && !l.StartsWith(Editor));
            File.WriteAllLines(call._file, lines.Concat(new[] { Mode + "Connect", Host + "127.0.0.1", Editor + editor }));
            return call;
        }

        public void Dispose() => File.WriteAllText(_file, _before);

        /// <summary>Unity writes it at the top of its log and gives it nowhere else. With another number the build would call another open editor.</summary>
        private static string EditorNumber()
        {
            if (!File.Exists(Application.consoleLogPath))
                return null;
            using (var reader = new StreamReader(new FileStream(Application.consoleLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                while (reader.ReadLine() is string line)
                    if (Own.Match(line) is Match found && found.Success)
                        return found.Groups["id"].Value;
            return null;
        }

        private static string Settings(string dataFolder) => Path.Combine(dataFolder, "boot.config");

        private static string Read(string dataFolder) => File.Exists(Settings(dataFolder)) ? File.ReadAllText(Settings(dataFolder)) : null;
    }
}
