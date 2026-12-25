using System;
using System.Linq;
using UnityEngine;

namespace MCPForUnity.Editor.Helpers
{
    /// <summary>
    /// Which process this is. Unity opens some windows in a process of their own, such as the standalone Profiler: it loads this
    /// package too, and a bridge there would take the editor's place in the list of open projects.
    /// </summary>
    internal static class EditorProcess
    {
        // ProcessService.level says it too, but not yet while the assemblies load, when the bridge decides to start.
        internal static readonly bool IsSecondary = Environment.GetCommandLineArgs().Contains("-ump-process-role");

        internal static bool HostsBridge => !IsSecondary
            && (!Application.isBatchMode || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("UNITY_MCP_ALLOW_BATCH")));
    }
}
