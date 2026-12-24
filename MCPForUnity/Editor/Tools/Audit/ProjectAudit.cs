using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using Newtonsoft.Json.Linq;
using UnityEngine;
#if UNITY_6000_6_OR_NEWER
using Unity.ProjectAuditor.Editor;
#endif

namespace MCPForUnity.Editor.Tools.Audit
{
    /// <summary>
    /// Unity's Project Auditor for an agent: the issues grouped by rule with the file and line of each, and what appeared since the
    /// audit before. Reports are kept in the project's Library folder, which is never committed.
    /// </summary>
    [McpForUnityTool("project_audit", AutoRegister = false, Group = "profiling")]
    public static class ProjectAudit
    {
#if !UNITY_6000_6_OR_NEWER
        public static object HandleCommand(JObject @params) =>
            new ErrorResponse($"Project Auditor is part of Unity from 6000.6 on; this editor is {Application.unityVersion}.");
#else
        private const string Actions = "run, status, issues", Folder = "Library/MCPForUnity/ProjectAudit", Extension = ".projectauditor", Rules = "com.unity.project-auditor-rules";
        private const int DefaultGroups = 20, DefaultPage = 50, MaxPage = 500, Examples = 3;
        private const double WaitSeconds = 20, Longest = 1200;

        private static readonly Dictionary<string, IssueCategory[]> Subjects = new Dictionary<string, IssueCategory[]>
        {
            ["code"] = new[] { IssueCategory.Code },
            ["settings"] = new[] { IssueCategory.ProjectSetting },
            ["assets"] = new[] { IssueCategory.AssetIssue },
            ["scenes"] = new[] { IssueCategory.GameObject },
        };

        private static double _started = -1;
        private static string _failure;

        public static async Task<object> HandleCommand(JObject @params)
        {
            var p = new ToolParams(@params ?? new JObject());
            switch (p.Get("action")?.ToLowerInvariant())
            {
                case "run": return await RunAsync(p);
                case "status":
                    await EditorWait.UntilAsync(() => !Running, WaitSeconds);
                    return Running ? StillRunning() : _failure != null ? new ErrorResponse(_failure) : Summary(p);
                case "issues": return Issues(p);
                default: return new ErrorResponse($"'action' must be one of: {Actions}.");
            }
        }

        private static bool Running => _started >= 0 && UnityEditor.EditorApplication.timeSinceStartup - _started < Longest;

        private static object StillRunning() => new SuccessResponse("The audit still runs: ask again with action=status, which waits for it.",
            new { running = true, seconds = Math.Round(UnityEditor.EditorApplication.timeSinceStartup - _started) });

        private static async Task<object> RunAsync(ToolParams p)
        {
            if (Running)
                return StillRunning();
            // The auditor compiles the scripts itself: with an error in them it never ends, and the editor stays blocked.
            if (UnityEditor.EditorUtility.scriptCompilationFailed)
                return new ErrorResponse("The audit needs scripts that compile: read_console shows the errors.");
            if (UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/" + Rules) == null)
                return new ErrorResponse($"Project Auditor needs its rules, a package that comes with the editor: add {Rules} with manage_packages (action=add_package).");
            string[] subjects = p.GetStringArray("subjects") ?? Array.Empty<string>();
            if (subjects.FirstOrDefault(s => !Subjects.ContainsKey(s.ToLowerInvariant())) is string unknown)
                return new ErrorResponse($"Unknown subject '{unknown}': {string.Join(", ", Subjects.Keys)}.");
            var categories = (subjects.Length == 0 ? Subjects.Values : subjects.Select(s => Subjects[s.ToLowerInvariant()])).SelectMany(c => c).ToArray();
            var parameters = new AnalysisParams(true)
            {
                OnCompleted = Completed,
                AssemblyNames = p.GetBool("include_packages") ? null : OwnAssemblies(),
                Categories = categories.Select(c => (Unity.ProjectAuditor.Editor.Core.SerializableEnum<IssueCategory>)c).ToArray(),
            };
            _failure = null;
            _started = UnityEditor.EditorApplication.timeSinceStartup;
            try
            {
                new ProjectAuditor().AuditAsync(parameters, null);
            }
            catch
            {
                _started = -1;
                throw;
            }
            await EditorWait.UntilAsync(() => !Running, WaitSeconds);
            return Running ? StillRunning() : _failure != null ? new ErrorResponse(_failure) : Summary(p);
        }

        /// <summary>The auditor compiles what it reads, assembly by assembly: packages would take minutes, for issues left out of the answer.</summary>
        private static string[] OwnAssemblies() => UnityEditor.Compilation.CompilationPipeline.GetAssemblies()
            .Where(a => a.sourceFiles.Any(f => f.StartsWith("Assets/", StringComparison.Ordinal))).Select(a => a.name).ToArray();

        /// <summary>The report before becomes what the new one is compared with.</summary>
        private static void Completed(Report report)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                if (File.Exists(Last))
                {
                    File.Copy(Last, Before, true);
                    File.Delete(Last);
                }
                report.Save(Last);
            }
            catch (Exception e)
            {
                _failure = $"The audit ran but its report could not be kept: {e.Message}";
            }
            finally
            {
                _started = -1;
            }
        }

        private static string Last => Folder + "/last" + Extension;
        private static string Before => Folder + "/before" + Extension;

        private static object Summary(ToolParams p)
        {
            if (!(Read(Last) is Report report))
                return new ErrorResponse("No audit was made yet: action=run.");
            var issues = Kept(report, p);
            var appeared = Appeared(report, issues, out bool compared);
            int most = Mathf.Clamp(p.GetInt("top") ?? DefaultGroups, 1, 200);
            var groups = issues.GroupBy(i => i.Id.AsString()).OrderBy(g => Rank(g.First().Severity)).ThenByDescending(g => g.Count()).ToList();
            return new SuccessResponse($"{issues.Count} issue(s) from {groups.Count} rule(s)" + (compared ? $", {appeared.Count} new since the audit before." : ", the first audit kept here."), new
            {
                rules = groups.Take(most).Select(g =>
                {
                    var rule = g.First().Id.GetDescriptor();
                    return new
                    {
                        rule = g.Key, title = rule?.Title, severity = g.First().Severity.ToString(), count = g.Count(), new_count = compared ? g.Count(appeared.Contains) : (int?)null,
                        areas = rule == null ? null : ((Areas)rule.Areas).ToString(), advice = Plain(rule?.Recommendation), where = g.Take(Examples).Select(Where),
                    };
                }),
                rules_left_out = Math.Max(0, groups.Count - most),
                next = "action=issues rule=<rule> lists every place; only_new=true only what appeared.",
            });
        }

        /// <summary>Without the tags the Project Auditor window reads.</summary>
        private static string Plain(string advice) => advice == null ? null : Regex.Replace(advice, "</?[bi]>", "");

        private static object Issues(ToolParams p)
        {
            if (!(Read(Last) is Report report))
                return new ErrorResponse("No audit was made yet: action=run.");
            string rule = p.Get("rule");
            var issues = Kept(report, p).Where(i => string.IsNullOrEmpty(rule) || i.Id.AsString() == rule).ToList();
            if (p.GetBool("only_new"))
            {
                issues = Appeared(report, issues, out bool compared).ToList();
                if (!compared)
                    return new ErrorResponse("There is only one audit: run another one to see what is new.");
            }
            int cursor = Math.Max(0, p.GetInt("cursor") ?? 0), size = Mathf.Clamp(p.GetInt("page_size") ?? DefaultPage, 1, MaxPage);
            var data = new Dictionary<string, object>
            {
                ["issues"] = issues.OrderBy(i => Rank(i.Severity)).ThenBy(i => i.RelativePath).ThenBy(i => i.Line).Skip(cursor).Take(size)
                    .Select(i => new { rule = i.Id.AsString(), severity = i.Severity.ToString(), what = i.Description, where = Where(i) }).ToList(),
                ["total"] = issues.Count,
            };
            if (cursor + size < issues.Count)
                data["next_cursor"] = cursor + size;
            return new SuccessResponse($"{issues.Count} issue(s).", data);
        }

        private static Report Read(string path)
        {
            if (!File.Exists(path))
                return null;
            var report = Report.Load(path, out string error);
            return string.IsNullOrEmpty(error) ? report : null;
        }

        /// <summary>The project's own issues of the areas asked for; what is in packages only on request.</summary>
        private static List<ReportItem> Kept(Report report, ToolParams p)
        {
            var areas = Areas.None;
            foreach (string name in p.GetStringArray("areas") ?? Array.Empty<string>())
                areas |= (Areas)Enum.Parse(typeof(Areas), name, true);
            string path = p.Get("path");
            bool packages = p.GetBool("include_packages");
            return report.GetAllIssues().Where(i => i.IsIssue() && i.Severity != Severity.Hidden && i.Severity != Severity.None)
                .Where(i => areas == Areas.None || i.HasAnyAreas(areas))
                .Where(i => packages || !(i.RelativePath ?? "").StartsWith("Packages/", StringComparison.Ordinal) && !(i.RelativePath ?? "").StartsWith("Library/", StringComparison.Ordinal))
                .Where(i => string.IsNullOrEmpty(path) || (i.RelativePath ?? "").IndexOf(path, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        /// <summary>
        /// What the audit before did not have, counted per rule, file and message: a line that only moved is not new, a second
        /// one like it is. Subjects the audit before did not look at are left out.
        /// </summary>
        private static HashSet<ReportItem> Appeared(Report report, List<ReportItem> issues, out bool compared)
        {
            var before = Read(Before);
            compared = before != null;
            if (!compared)
                return new HashSet<ReportItem>();
            var known = before.GetAllIssues().GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
            return new HashSet<ReportItem>(issues.Where(i => before.HasCategory(i.Category)).Where(i =>
            {
                known.TryGetValue(Key(i), out int left);
                known[Key(i)] = left - 1;
                return left <= 0;
            }));
        }

        private static string Key(ReportItem issue) => $"{issue.Id.AsString()}|{issue.RelativePath}|{issue.Description}";

        private static string Where(ReportItem issue) => string.IsNullOrEmpty(issue.RelativePath) ? issue.Description
            : issue.Line > 0 ? $"{issue.RelativePath}:{issue.Line}" : issue.RelativePath;

        /// <summary>Unity numbers them from the gravest, with some names for the same number; 0 is the rule's own default.</summary>
        private static int Rank(Severity severity) => severity == Severity.Default ? (int)Severity.Moderate : (int)severity;
#endif
    }
}
