using System;
using System.Threading.Tasks;
using UnityEditor;

namespace MCPForUnity.Editor.Helpers
{
    /// <summary>Waits on the editor's own updates, so the editor goes on working while a tool waits.</summary>
    internal static class EditorWait
    {
        /// <summary>True as soon as it is ready, false once the time is over. <paramref name="eachUpdate"/> runs before each look.</summary>
        internal static Task<bool> UntilAsync(Func<bool> ready, double seconds, Action eachUpdate = null)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            double limit = EditorApplication.timeSinceStartup + seconds;

            void Tick()
            {
                try
                {
                    eachUpdate?.Invoke();
                    bool isReady = ready();
                    if (!isReady && EditorApplication.timeSinceStartup < limit)
                        return;
                    EditorApplication.update -= Tick;
                    done.TrySetResult(isReady);
                }
                catch (Exception e)
                {
                    EditorApplication.update -= Tick;
                    done.TrySetException(e);
                }
            }

            EditorApplication.update += Tick;
            return done.Task;
        }
    }
}
