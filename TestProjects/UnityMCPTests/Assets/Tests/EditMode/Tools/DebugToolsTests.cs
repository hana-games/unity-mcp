using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Helpers.Internals;
using MCPForUnity.Editor.Tools.Player;
using MCPForUnity.Editor.Tools.Profiler;
using MCPForUnity.Editor.Tools.UiDebug;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace MCPForUnityTests.Editor.Tools
{
    /// <summary>The debugging tools against things whose answer is known beforehand.</summary>
    public class DebugToolsTests
    {
        private const string Leak = "McpLeakedTexture";
        private static Texture2D _held;
        private EditorWindow _window;

        private static IEnumerator Ask(Task<object> task, System.Action<JObject> answered)
        {
            while (!task.IsCompleted)
                yield return null;
            answered(JObject.FromObject(task.Result));
        }

        private static IEnumerator Profile(JObject request, System.Action<JObject> answered) => Ask(ManageProfiler.HandleCommand(request), answered);

        [TearDown]
        public void CloseWhatWasOpened()
        {
            UiLayoutView.Hide();
            StyleTrial.Revert();
            if (_window)
                _window.Close();
            Object.DestroyImmediate(_held);
        }

        [Test]
        public void AnInternalTypeThatChanged_SaysWhatIsMissing()
        {
            var type = new InternalType("UnityEngine.Mathf, UnityEngine.CoreModule");
            type.Method("Abs", typeof(float));
            Assert.IsNull(type.Refusal);
            type.Property("noSuchProperty");
            StringAssert.Contains("Mathf.noSuchProperty", type.Refusal);
            StringAssert.Contains("No.Such.Type", new InternalType("No.Such.Type, Nowhere").Refusal);
        }

        [Test]
        public void ThisUnity_StillHasWhatTheToolsRead()
        {
            Assert.IsNull(FrameDebuggerApi.Refusal);
            Assert.IsNull(UiStyleApi.Refusal);
            Assert.IsNull(StandaloneProfilerApi.Refusal);
        }

        [UnityTest]
        public IEnumerator ASnapshot_ShowsTheTextureAStaticHolds_AndWhoHoldsIt()
        {
            _held = new Texture2D(512, 512, TextureFormat.RGBA32, false) { name = Leak };
            string path = Path.Combine(Application.temporaryCachePath, "mcp-test.snap");
            JObject answer = null;
            try
            {
                yield return Profile(new JObject { ["action"] = "memory_take_snapshot", ["snapshot_path"] = path }, a => answer = a);
                Assert.IsTrue(answer.Value<bool>("success"), answer.ToString());
                yield return Profile(new JObject { ["action"] = "memory_analyze", ["snapshot_path"] = path }, a => answer = a);
                Assert.IsTrue(answer.Value<bool>("success"), answer.ToString());
                yield return Profile(new JObject { ["action"] = "memory_objects", ["name"] = Leak, ["type"] = "Texture2D" }, a => answer = a);
                Assert.AreEqual(1, answer["data"].Value<int>("total"), answer.ToString());
                yield return Profile(new JObject { ["action"] = "memory_holders", ["object"] = Leak }, a => answer = a);
                StringAssert.Contains(nameof(DebugToolsTests) + "._held", answer.ToString());
                yield return Profile(new JObject { ["action"] = "memory_compare_snapshots", ["snapshot_a"] = path, ["snapshot_b"] = path }, a => answer = a);
                Assert.AreEqual(0, answer["data"].Value<double>("engine_mb"), answer.ToString());
            }
            finally
            {
                // The analysis keeps its last snapshot open; it lets go of it when scripts reload.
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        [UnityTest]
        public IEnumerator ACapture_SavedAndLoaded_GivesTheSameFrames()
        {
            string path = Path.Combine(Application.temporaryCachePath, "mcp-test.data");
            JObject answer = null;
            yield return Profile(new JObject { ["action"] = "analyze_frames", ["frames"] = 10 }, a => answer = a);
            Assert.IsTrue(answer.Value<bool>("success"), answer.ToString());
            Assert.Greater(((JArray)answer["data"]["by_time"]).Count, 0);
            yield return Profile(new JObject { ["action"] = "capture_save", ["capture_path"] = path }, a => answer = a);
            Assert.IsTrue(answer.Value<bool>("success"), answer.ToString());
            yield return Profile(new JObject { ["action"] = "capture_compare", ["capture_a"] = path, ["capture_b"] = path }, a => answer = a);
            Assert.AreEqual(0, answer["data"].Value<double>("change_ms_per_frame"), answer.ToString());
            yield return Profile(new JObject { ["action"] = "get_frame", ["depth"] = 2, ["min_ms"] = 0 }, a => answer = a);
            Assert.Greater(answer["data"].Value<int>("total"), 0, answer.ToString());
            string deepest = (string)answer["data"]["markers"].OrderByDescending(m => m.Value<int>("level")).First()["name"];
            yield return Profile(new JObject { ["action"] = "get_frame", ["path"] = deepest }, a => answer = a);
            Assert.AreEqual(deepest, answer["data"].Value<string>("root"), answer.ToString());
            File.Delete(path);
        }

        [Test]
        public void ABuild_IsToldToCallThisEditor_AndItsSettingsArePutBack()
        {
            string folder = Path.Combine(Application.temporaryCachePath, "mcp-test-build"), settings = Path.Combine(folder, "boot.config");
            Directory.CreateDirectory(folder);
            File.WriteAllText(settings, "gfx-enable-gfx-jobs=1\n");
            Assert.IsFalse(PlayerCall.IsDevelopment(folder));
            const string built = "player-connection-mode=Listen\nplayer-connection-guid=1\nplayer-connection-ip=192.0.2.1\ngfx-enable-gfx-jobs=1\n";
            File.WriteAllText(settings, built);
            Assert.IsTrue(PlayerCall.IsDevelopment(folder));
            using (var call = PlayerCall.Prepare(folder))
            {
                if (call == null)
                    Assert.Ignore("This editor's number is not in its log.");
                string[] lines = File.ReadAllLines(settings);
                CollectionAssert.IsSubsetOf(new[] { "player-connection-mode=Connect", "player-connection-ip=127.0.0.1", "gfx-enable-gfx-jobs=1" }, lines);
                CollectionAssert.DoesNotContain(lines, "player-connection-guid=1");
            }
            Assert.AreEqual(built, File.ReadAllText(settings));
            Directory.Delete(folder, true);
        }

        [TestCase(-1187868760, true)]
        [TestCase(1763834460, true)]
        [TestCase(-1, false)]
        [TestCase(0, false)]
        public void APlayersNumber_MayBeNegative(int id, bool player) => Assert.AreEqual(player, ProfiledPlayer.IsPlayer(id));

        [Test]
        public void ASelector_FindsElementsLikeUss()
        {
            var root = new VisualElement();
            var shop = new VisualElement();
            shop.AddToClassList("shop");
            var buy = new Button { name = "buy" };
            buy.AddToClassList("cta");
            shop.Add(buy);
            root.Add(shop);
            root.Add(new Button { name = "other" });

            Assert.AreEqual(2, UiFinder.Find(root, "Button").Count);
            Assert.AreSame(buy, UiFinder.Find(root, ".shop Button#buy.cta").Single());
            Assert.IsEmpty(UiFinder.Find(root, ".shop #other"));
        }

        [UnityTest]
        public IEnumerator ALayout_TellsWhatOverlaps_ShowsIt_AndPutsAPartAlone()
        {
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.titleContent = new GUIContent("McpLayout");
            _window.position = new Rect(50, 50, 300, 300);
            _window.Show();
            var row = new VisualElement { name = "row", style = { width = 100, height = 40, flexDirection = FlexDirection.Row } };
            var first = new VisualElement { name = "first", style = { width = 50, height = 40, flexShrink = 0 } };
            var second = new VisualElement { name = "second", style = { width = 90, height = 40, flexShrink = 0, marginLeft = -20 } };
            var badge = new VisualElement { name = "badge", style = { position = Position.Absolute, left = 0, top = 0, width = 30, height = 30 } };
            row.Add(first);
            row.Add(second);
            row.Add(badge);
            _window.rootVisualElement.Add(row);
            for (int i = 0; i < 10 && !(second.worldBound.width > 0); i++)
                yield return null;
            if (!(second.worldBound.width > 0))
                Assert.Ignore("This editor lays no window out.");

            JObject Ask(string action, string view = null) =>
                JObject.FromObject(DebugUi.HandleCommand(new JObject { ["action"] = action, ["window"] = "McpLayout", ["selector"] = "#row", ["view"] = view }));

            var told = Ask("layout", "overlaps")["data"]["problems"].Select(x => $"{x["kind"]} {((string)x["element"]).Split(' ').Last()}").ToArray();
            CollectionAssert.AreEquivalent(new[] { "overlap #second", "outside #second" }, told);
            Assert.IsNotNull(_window.rootVisualElement.Q("mcp-layout-view"));
            Assert.IsFalse(Ask("layout", "nope").Value<bool>("success"));

            Assert.IsTrue(Ask("isolate").Value<bool>("success"));
            yield return null;
            Assert.AreEqual(Visibility.Hidden, _window.rootVisualElement.resolvedStyle.visibility);
            Assert.AreEqual(Visibility.Visible, first.resolvedStyle.visibility);

            Ask("revert_styles");
            yield return null;
            Assert.IsNull(_window.rootVisualElement.Q("mcp-layout-view"));
            Assert.AreEqual(Visibility.Visible, _window.rootVisualElement.resolvedStyle.visibility);
        }

        [UnityTest]
        public IEnumerator APress_IsExplained_AndATriedStylePutBack()
        {
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(50, 50, 300, 300);
            _window.Show();
            var button = new Button { name = "play", text = "Play" };
            var veil = new VisualElement { name = "veil", style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0 } };
            _window.rootVisualElement.Add(button);
            for (int i = 0; i < 10 && !(button.worldBound.width > 0); i++)
                yield return null;
            if (!(button.worldBound.width > 0))
                Assert.Ignore("This editor lays no window out.");
            var none = new List<UiFinder.Shown>();

            Assert.IsTrue(UiPress.Check(button, null, none).Receives);
            _window.rootVisualElement.Add(veil);
            yield return null;
            var covered = UiPress.Check(button, null, none);
            Assert.IsFalse(covered.Receives);
            StringAssert.Contains("#veil", string.Join(" ", covered.Reasons));

            veil.RemoveFromHierarchy();
            button.SetEnabled(false);
            StringAssert.Contains("disabled", string.Join(" ", UiPress.Check(button, null, none).Reasons));

            Assert.IsNull(StyleTrial.Set(button, "width", "50%"));
            Assert.AreEqual(LengthUnit.Percent, button.style.width.value.unit);
            Assert.IsNotNull(StyleTrial.Set(button, "padding", "4px"), "a shorthand is refused, with the reason");
            Assert.AreEqual(1, StyleTrial.Revert());
            Assert.AreEqual(StyleKeyword.Null, button.style.width.keyword);
        }

        [TestCase(typeof(StyleLength), "12px", true)]
        [TestCase(typeof(StyleLength), "auto", true)]
        [TestCase(typeof(StyleLength), "12em", false)]
        [TestCase(typeof(StyleColor), "rgba(255, 0, 0, 0.5)", true)]
        [TestCase(typeof(StyleColor), "#ff0000", true)]
        [TestCase(typeof(StyleEnum<DisplayStyle>), "none", true)]
        [TestCase(typeof(StyleEnum<FlexDirection>), "row-reverse", true)]
        [TestCase(typeof(StyleEnum<FlexDirection>), "sideways", false)]
        public void AStyleValue_IsReadOrRefused(System.Type type, string text, bool expected) =>
            Assert.AreEqual(expected, StyleTrial.TryRead(type, text, out _));

        [Test]
        public void APlayersException_IsReadAsAProblem()
        {
            PlayerLog.Clear();
            PlayerLog.Add(7, new byte[] { (byte)LogType.Log, 0, 0, 0 }.Concat(Encoding.UTF8.GetBytes("hello")).ToArray());
            PlayerLog.Add(7, new byte[] { (byte)LogType.Exception, 0, 0, 0 }.Concat(Encoding.UTF8.GetBytes("é broke")).ToArray());
            Assert.AreEqual("é broke", PlayerLog.Read(0, true, null).Single().Text);
            Assert.AreEqual(2, PlayerLog.Read(0, false, null).Count);
            PlayerLog.Clear();
        }

        [Test]
        public void OnlyThisProjectsBuilds_AreStarted()
        {
            Assert.IsTrue(DebugPlayer.IsOurs(Path.Combine(Path.GetDirectoryName(Application.dataPath), "Builds", "Game.exe")));
            Assert.IsFalse(DebugPlayer.IsOurs(Path.Combine(Path.GetTempPath(), "Other", "Game.exe")));
            Assert.IsFalse(DebugPlayer.IsOurs(Path.GetDirectoryName(Application.dataPath) + "-other/Game.exe"));
        }
    }
}
