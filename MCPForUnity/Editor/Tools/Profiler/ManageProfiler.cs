using System;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using Newtonsoft.Json.Linq;

namespace MCPForUnity.Editor.Tools.Profiler
{
    [McpForUnityTool("manage_profiler", AutoRegister = false, Group = "profiling")]
    public static class ManageProfiler
    {
        public static async Task<object> HandleCommand(JObject @params)
        {
            if (@params == null)
                return new ErrorResponse("Parameters cannot be null.");

            var p = new ToolParams(@params);
            string action = p.Get("action")?.ToLowerInvariant();

            if (string.IsNullOrEmpty(action))
                return new ErrorResponse("'action' parameter is required.");

            try
            {
                switch (action)
                {
                    // Session
                    case "profiler_start":
                        return SessionOps.Start(@params);
                    case "profiler_stop":
                        return SessionOps.Stop(@params);
                    case "profiler_status":
                        return SessionOps.Status(@params);
                    case "profiler_set_areas":
                        return SessionOps.SetAreas(@params);

                    // Counters
                    case "record_frames":
                        return await FrameRecordOps.RecordAsync(@params);
                    case "get_frame_timing":
                        return FrameTimingOps.GetFrameTiming(@params);
                    case "get_counters":
                        return await CounterOps.GetCountersAsync(@params);
                    case "get_object_memory":
                        return ObjectMemoryOps.GetObjectMemory(@params);

                    // Frames as data
                    case "analyze_frames":
                        return await Frames.FrameAnalysisOps.AnalyzeAsync(@params);
                    case "get_frame":
                        return Frames.FrameAnalysisOps.GetFrame(@params);
                    case "capture_save":
                        return Frames.CaptureOps.Save(@params);
                    case "capture_load":
                        return Frames.CaptureOps.Load(@params);
                    case "capture_list":
                        return Frames.CaptureOps.List(@params);
                    case "capture_compare":
                        return Frames.CaptureOps.Compare(@params);
                    case "open_standalone_profiler":
                        return Frames.CaptureOps.OpenStandalone(@params);

                    // Memory Snapshot
                    case "memory_take_snapshot":
                        return await MemorySnapshotOps.TakeSnapshotAsync(@params);
                    case "memory_list_snapshots":
                        return MemorySnapshotOps.ListSnapshots(@params);
                    case "memory_compare_snapshots":
                        return await Memory.MemoryAnalysisOps.CompareAsync(@params);
                    case "memory_analyze":
                        return await Memory.MemoryAnalysisOps.AnalyzeAsync(@params);
                    case "memory_objects":
                        return await Memory.MemoryAnalysisOps.ObjectsAsync(@params);
                    case "memory_holders":
                        return await Memory.MemoryAnalysisOps.HoldersAsync(@params);

                    // Frame Debugger
                    case "frame_debugger_enable":
                        return await FrameDebuggerOps.EnableAsync(@params);
                    case "frame_debugger_disable":
                        return FrameDebuggerOps.Disable(@params);
                    case "frame_debugger_get_events":
                        return await FrameDebuggerOps.GetEventsAsync(@params);
                    case "frame_debugger_analyze":
                        return await FrameDebuggerOps.AnalyzeAsync(@params);
                    case "frame_debugger_get_event":
                        return await FrameDebuggerOps.GetEventAsync(@params);

                    // Utility
                    case "ping":
                        return new SuccessResponse("manage_profiler is available.", new
                        {
                            tool = "manage_profiler",
                            group = "profiling"
                        });

                    default:
                        return new ErrorResponse(
                            $"Unknown action: '{action}'. Valid actions: "
                            + "profiler_start, profiler_stop, profiler_status, profiler_set_areas, "
                            + "record_frames, get_frame_timing, get_counters, get_object_memory, "
                            + "analyze_frames, get_frame, capture_save, capture_load, capture_list, capture_compare, open_standalone_profiler, "
                            + "memory_take_snapshot, memory_list_snapshots, memory_analyze, memory_objects, memory_holders, memory_compare_snapshots, "
                            + "frame_debugger_enable, frame_debugger_disable, frame_debugger_analyze, frame_debugger_get_events, frame_debugger_get_event, "
                            + "ping.");
                }
            }
            catch (Exception ex)
            {
                McpLog.Error($"[ManageProfiler] Action '{action}' failed: {ex}");
                return new ErrorResponse($"Error in action '{action}': {ex.Message}");
            }
        }
    }
}
