// Added in this fork of Jasper0122/CLI-Anything-Arcgis-Pro (Apache-2.0). See CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ProSimpleMapExport
{
    // Geoprocessing can outlast any client timeout, so every tool runs as a job: the call waits a
    // while and, if the tool is still busy, returns a job id to follow up with gp_status.
    internal static partial class BridgeServer
    {
        private class GpJob
        {
            public int Id; public string Tool; public DateTime Started = DateTime.Now;
            public CancellationTokenSource Cancel = new CancellationTokenSource();
            public Task<object> Task; public volatile string Progress;
        }
        private static readonly Dictionary<int, GpJob> Jobs = new Dictionary<int, GpJob>();
        private static int _lastJob;

        private static TimeSpan WaitTime(JsonElement root) => TimeSpan.FromSeconds(Math.Clamp(Num(root, "wait_seconds") ?? 45, 0, 120));

        private static object DoStartGp(JsonElement root)
        {
            var job = new GpJob { Id = Interlocked.Increment(ref _lastJob), Tool = Str(root, "tool") };
            job.Task = Task.Run(() => DoRunGp(root, job));
            lock (Jobs)
            {
                Jobs[job.Id] = job;
                foreach (var old in Jobs.Values.Where(j => j.Task.IsCompleted).OrderBy(j => j.Id).SkipLast(20).ToList()) Jobs.Remove(old.Id);
            }
            return Report(job, WaitTime(root));
        }

        private static GpJob BusyJob(TimeSpan patience)
        {
            GpJob[] active; lock (Jobs) active = Jobs.Values.Where(j => !j.Task.IsCompleted).ToArray();
            if (active.Length == 0) return null;
            Task.WaitAny(new Task[] { Task.WhenAll(active.Select(j => (Task)j.Task)) }, patience);
            return active.FirstOrDefault(j => !j.Task.IsCompleted);
        }

        private static object DoGpStatus(JsonElement root)
        {
            GpJob job;
            lock (Jobs)
            {
                if (!(Num(root, "job_id") is double id))
                    return new { jobs = Jobs.Values.OrderBy(j => j.Id).Select(j => new { job_id = j.Id, tool = j.Tool, running = !j.Task.IsCompleted }).ToArray() };
                if (!Jobs.TryGetValue((int)id, out job)) throw new Exception($"no such job in this Pro session: {id}");
            }
            if (root.TryGetProperty("cancel", out var c) && c.ValueKind == JsonValueKind.True) job.Cancel.Cancel();
            return Report(job, WaitTime(root));
        }

        private static object Report(GpJob job, TimeSpan wait)
        {
            if (Task.WaitAny(new Task[] { job.Task }, wait) == 0) return job.Task.GetAwaiter().GetResult();   // result, or the tool's exception
            return new
            {
                running = true, job_id = job.Id, tool = job.Tool, elapsed_seconds = Math.Round((DateTime.Now - job.Started).TotalSeconds),
                cancel_requested = job.Cancel.IsCancellationRequested, progress = job.Progress,
                hint = "still working: call gp_status with this job_id until it finishes; do not start the tool again"
            };
        }
    }
}
