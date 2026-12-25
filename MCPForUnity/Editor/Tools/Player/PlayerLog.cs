using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MCPForUnity.Editor.Helpers;
using UnityEditor.Networking.PlayerConnection;
using UnityEngine;
using UnityEngine.Networking.PlayerConnection;

namespace MCPForUnity.Editor.Tools.Player
{
    /// <summary>
    /// What a connected development build writes to its log, as it writes it. The messages are the ones Unity's Console listens
    /// to when a player is attached; they are kept here so that reading them needs no window and mixes with nothing of the editor's.
    /// </summary>
    internal static class PlayerLog
    {
        internal const int Kept = 2000;
        private const int TypeBytes = 4;
        private static readonly Guid Message = new Guid("394ada03-8ba0-4f26-b001-1a6cdeb05a62");
        private static readonly Queue<Line> Lines = new Queue<Line>();
        private static bool _listening;
        private static int _written;

        internal sealed class Line
        {
            internal int Number, Player;
            internal LogType Type;
            internal string Text;

            internal bool IsProblem => Type == LogType.Error || Type == LogType.Exception || Type == LogType.Assert;
        }

        internal static void Listen()
        {
            if (_listening)
                return;
            _listening = true;
            EditorConnection.instance.Initialize();
            EditorConnection.instance.Register(Message, OnMessage);
        }

        internal static void Forget()
        {
            if (_listening)
                EditorConnection.instance.Unregister(Message, OnMessage);
            _listening = false;
        }

        internal static void Clear() => Lines.Clear();

        internal static List<Line> Read(int after, bool problemsOnly, string containing) => Lines
            .Where(l => l.Number > after && (!problemsOnly || l.IsProblem))
            .Where(l => string.IsNullOrEmpty(containing) || l.Text.IndexOf(containing, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

        internal static int Problems => Lines.Count(l => l.IsProblem);

        private static void OnMessage(MessageEventArgs message) => Add(message.playerId, message.data);

        internal static void Add(int player, byte[] data)
        {
            if (data == null || data.Length < TypeBytes)
                return;
            var type = Enum.IsDefined(typeof(LogType), (int)data[0]) ? (LogType)data[0] : LogType.Log;
            Lines.Enqueue(new Line
            {
                Number = ++_written, Player = player, Type = type,
                Text = Encoding.UTF8.GetString(data, TypeBytes, data.Length - TypeBytes).Trim(),
            });
            while (Lines.Count > Kept)
                Lines.Dequeue();
        }
    }
}
