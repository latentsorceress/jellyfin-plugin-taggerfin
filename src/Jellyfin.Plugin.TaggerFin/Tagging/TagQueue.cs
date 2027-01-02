using Jellyfin.Plugin.TaggerFin.Unify;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TaggerFin.Tagging;

/// <summary>One thing TaggerFin is doing, will do, or did since Jellyfin started.</summary>
public sealed class TagJob
{
    public string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary>"Scan", "Write", "Undo", "Preview" or "Apply".</summary>
    public string Kind { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    /// <summary>"Queued", "Running", "Done", "Failed" or "Cancelled".</summary>
    public string State { get; internal set; } = "Queued";

    public double Progress { get; internal set; }

    public string Message { get; internal set; } = string.Empty;

    public DateTime Queued { get; } = DateTime.Now;

    public DateTime? Started { get; internal set; }

    public DateTime? Finished { get; internal set; }

    /// <summary>A queued job can be taken out, and a scan or preview can be stopped. A write, undo or apply is never cut short.</summary>
    public bool CanCancel => State == "Queued" || (Kind is TagQueue.Scan or TagQueue.Preview && State == "Running");

    internal Func<TagJob, string> Work { get; init; } = _ => string.Empty;

    /// <summary>Set by the work when it ended early, so the job shows as failed with its own message.</summary>
    internal bool Problem { get; set; }

    /// <summary>More lines for the action log.</summary>
    internal List<string> Details { get; } = [];

    internal CancellationTokenSource Stop { get; } = new();

    internal TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void Report(double progress, string message)
    {
        // Late progress must not overwrite the result.
        if (Finished is null)
        {
            Progress = progress;
            Message = message;
        }
    }
}

/// <summary>Does jobs one at a time, in the order they came. Scans have one queue, writes and undos another, previews and applies a third.</summary>
public sealed class TagQueue
{
    public const string Scan = "Scan";
    public const string Write = "Write";
    public const string Undo = "Undo";
    public const string Preview = "Preview";
    public const string Apply = "Apply";

    private const int FinishedKept = 5;

    private readonly object _lock = new();
    private readonly List<TagJob> _jobs = [];
    private readonly SemaphoreSlim _gate;
    private readonly ActionLog _log;
    private readonly ILogger _logger;
    private bool _working;

    /// <param name="gate">Held while there is work, so nothing else gets in between the jobs.</param>
    /// <param name="log">Gets every job that ended.</param>
    /// <param name="logger">Gets failures.</param>
    public TagQueue(SemaphoreSlim gate, ActionLog log, ILogger logger)
    {
        _gate = gate;
        _log = log;
        _logger = logger;
    }

    public bool IsWorking
    {
        get
        {
            lock (_lock)
            {
                return _working;
            }
        }
    }

    /// <summary>Running first, then waiting in the order they will run, then the last few finished, newest first.</summary>
    public List<TagJob> Jobs()
    {
        lock (_lock)
        {
            return _jobs.Where(j => j.State == "Running")
                .Concat(_jobs.Where(j => j.State == "Queued"))
                .Concat(_jobs.Where(j => j.Finished is not null).OrderByDescending(j => j.Finished))
                .ToList();
        }
    }

    public TagJob Add(TagJob job)
    {
        lock (_lock)
        {
            _jobs.Add(job);
            if (!_working)
            {
                _working = true;
                _ = Task.Run(WorkAsync);
            }
        }

        return job;
    }

    /// <summary>Takes a waiting job out, or stops a scan or preview. False if the job is gone or can't be stopped.</summary>
    public bool Cancel(string id)
    {
        lock (_lock)
        {
            var job = _jobs.FirstOrDefault(j => j.Id == id);
            if (job is not { CanCancel: true })
            {
                return false;
            }

            job.Stop.Cancel();
            if (job.State == "Queued")
            {
                End(job, "Cancelled", "Taken out of the queue.");
                job.Completion.TrySetCanceled();
            }

            return true;
        }
    }

    private async Task WorkAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            while (Next() is { } job)
            {
                Run(job);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private TagJob? Next()
    {
        lock (_lock)
        {
            var job = _jobs.FirstOrDefault(j => j.State == "Queued");
            _working = job is not null;
            if (job is not null)
            {
                job.State = "Running";
                job.Started = DateTime.Now;
            }

            return job;
        }
    }

    private void Run(TagJob job)
    {
        try
        {
            var message = job.Work(job);
            lock (_lock)
            {
                End(job, job.Problem ? "Failed" : "Done", message);
            }

            job.Completion.TrySetResult();
        }
        catch (OperationCanceledException) when (job.Stop.IsCancellationRequested)
        {
            lock (_lock)
            {
                End(job, "Cancelled", job.Kind == Scan ? "Stopped. What was read so far is kept." : "Stopped. Nothing was changed.");
            }

            job.Completion.TrySetCanceled();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TaggerFin: {Job} failed", job.Title);
            lock (_lock)
            {
                End(job, "Failed", "Failed: " + ex.Message);
            }

            job.Completion.TrySetException(ex);
            _ = job.Completion.Task.Exception; // seen: nobody may be waiting for it
        }
    }

    private void End(TagJob job, string state, string message)
    {
        job.State = state;
        job.Message = message;
        job.Finished = DateTime.Now;
        if (state == "Done")
        {
            job.Progress = 100;
        }

        _log.Add(new LogEntry
        {
            Started = job.Started ?? job.Queued, Finished = job.Finished.Value, Kind = job.Kind, Title = job.Title,
            State = state, Message = message, Details = job.Details,
        });
        foreach (var old in _jobs.Where(j => j.Finished is not null).OrderByDescending(j => j.Finished).Skip(FinishedKept).ToList())
        {
            _jobs.Remove(old);
        }
    }
}
