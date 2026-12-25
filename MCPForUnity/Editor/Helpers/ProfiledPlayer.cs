using UnityEditorInternal;

namespace MCPForUnity.Editor.Helpers
{
    /// <summary>The player the profiler reads instead of this editor. Its number may be negative: only two values mean none.</summary>
    internal static class ProfiledPlayer
    {
        internal const int None = 0, Editor = -1;

        internal static int Id => IsPlayer(ProfilerDriver.connectedProfiler) ? ProfilerDriver.connectedProfiler : None;

        internal static bool Any => Id != None;

        internal static bool IsPlayer(int id) => id != None && id != Editor;
    }
}
