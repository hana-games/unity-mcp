using System.Reflection;

namespace MCPForUnity.Editor.Helpers.Internals
{
    /// <summary>Starts Unity's Profiler in its own process. The menu that does it asks for a confirmation first.</summary>
    internal static class StandaloneProfilerApi
    {
        private static readonly InternalType Provider = new InternalType("UnityEditor.ProfilerRoleProvider, UnityEditor.CoreModule");
        private static readonly MethodInfo Start = Provider.Method("LaunchProfilerProcess");

        internal static string Refusal => Provider.Refusal;

        internal static void Launch() => Start.Invoke(null, null);
    }
}
