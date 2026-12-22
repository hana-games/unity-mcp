using System.Collections;
using MCPForUnity.Editor.Tools.Profiler;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine.TestTools;
using UProfiler = UnityEngine.Profiling.Profiler;

namespace MCPForUnityTests.Editor.Tools
{
    /// <summary>A run of frames read back: what an agent is told is what was recorded, and the profiler is left as it was.</summary>
    public class ProfilerRecordFramesTests
    {
        private static IEnumerator Record(JObject request, System.Action<JObject> answered)
        {
            request["action"] = "record_frames";
            var task = ManageProfiler.HandleCommand(request);
            while (!task.IsCompleted)
                yield return null;
            answered(JObject.FromObject(task.Result));
        }

        [UnityTest]
        public IEnumerator RecordFrames_ReadsBackItsFrames_AndLeavesTheProfilerAsItWas()
        {
            bool before = UProfiler.enabled;
            JObject answer = null;
            yield return Record(new JObject { ["frames"] = 20, ["top"] = 3, ["budget_ms"] = 0.0001 }, result => answer = result);

            Assert.IsTrue(answer.Value<bool>("success"), answer.ToString());
            var data = (JObject)answer["data"];
            Assert.That(data.Value<int>("frames"), Is.InRange(1, 20));
            Assert.AreEqual(data.Value<int>("frames"), data.Value<int>("over_budget"), "no frame fits in a tenth of a microsecond");
            Assert.Greater(data.Value<double>("average_ms"), 0);
            Assert.GreaterOrEqual(data.Value<double>("worst_ms"), data.Value<double>("p95_ms"));
            Assert.AreEqual(3, ((JArray)data["worst_frame"]["markers"]).Count);
            Assert.IsNotNull(data["ui_toolkit"]["layout"]);
            Assert.AreEqual(before, UProfiler.enabled);
        }
    }
}
