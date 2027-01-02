using Jellyfin.Plugin.TaggerFin.Tagging;
using Jellyfin.Plugin.TaggerFin.Unify;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace TaggerFin.Tests;

public sealed class TagQueueTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<string> _log = [];
    private readonly string _folder = Directory.CreateTempSubdirectory("tf-log").FullName;
    private readonly ActionLog _actions;
    private readonly TagQueue _queue;

    public TagQueueTests()
    {
        _actions = new ActionLog(() => Path.Combine(_folder, "actions.jsonl"));
        _queue = new TagQueue(_gate, _actions, NullLogger.Instance);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private TagJob Job(string kind, string name, Func<TagJob, string>? work = null) => new()
    {
        Kind = kind,
        Title = name,
        Work = work ?? (_ =>
        {
            _log.Add(name);
            return name;
        }),
    };

    [Fact]
    public async Task JobsRunInOrderAndAreLogged()
    {
        await _gate.WaitAsync(); // hold the worker until everything is queued
        _queue.Add(Job(TagQueue.Write, "one"));
        var last = _queue.Add(Job(TagQueue.Undo, "two"));
        Assert.Equal(["one", "two"], _queue.Jobs().Select(j => j.Title));
        _gate.Release();
        await last.Completion.Task.WaitAsync(Limit);
        Assert.Equal(["one", "two"], _log);
        Assert.Equal(["two", "one"], _actions.Latest(10).Select(e => e.Title));
    }

    [Fact]
    public void TheLogKeepsTheNewestAndSkipsBrokenLines()
    {
        for (var i = 1; i <= ActionLog.Kept + 101; i++)
        {
            _actions.Add(new LogEntry { Title = i.ToString() });
        }

        Assert.Equal(ActionLog.Kept, _actions.Latest(int.MaxValue).Count);
        File.AppendAllText(Path.Combine(_folder, "actions.jsonl"), "{\"Title\":\"cut");
        Assert.Equal((ActionLog.Kept + 101).ToString(), _actions.Latest(1)[0].Title);
    }

    [Fact]
    public async Task WaitingJobsCanBeCancelledButNotARunningWrite()
    {
        using var started = new SemaphoreSlim(0);
        using var finish = new SemaphoreSlim(0);
        var write = _queue.Add(Job(TagQueue.Write, "write", _ =>
        {
            started.Release();
            finish.Wait(Limit);
            return string.Empty;
        }));
        var waiting = _queue.Add(Job(TagQueue.Write, "waiting"));
        Assert.True(await started.WaitAsync(Limit));
        Assert.False(_queue.Cancel(write.Id));
        Assert.True(_queue.Cancel(waiting.Id));
        finish.Release();
        await write.Completion.Task.WaitAsync(Limit);
        Assert.Equal("Done", write.State);
        Assert.Equal("Cancelled", waiting.State);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task AFailureIsShownAndTheNextJobStillRuns()
    {
        var bad = _queue.Add(Job(TagQueue.Write, "bad", _ => throw new IOException("disk")));
        var next = _queue.Add(Job(TagQueue.Write, "next"));
        await next.Completion.Task.WaitAsync(Limit);
        Assert.Equal("Failed", bad.State);
        Assert.Contains("disk", bad.Message);
        Assert.Equal(["next"], _log);
        Assert.Equal(["Done", "Failed"], _actions.Latest(2).Select(e => e.State));
    }

    [Fact]
    public async Task ARunningPreviewCanBeStoppedButNotAnApply()
    {
        using var started = new SemaphoreSlim(0);
        using var finish = new SemaphoreSlim(0);
        var preview = _queue.Add(Job(TagQueue.Preview, "preview", job =>
        {
            started.Release();
            job.Stop.Token.WaitHandle.WaitOne(Limit);
            job.Stop.Token.ThrowIfCancellationRequested();
            return string.Empty;
        }));
        var apply = _queue.Add(Job(TagQueue.Apply, "apply", _ =>
        {
            started.Release();
            finish.Wait(Limit);
            return string.Empty;
        }));
        Assert.True(await started.WaitAsync(Limit));
        Assert.True(_queue.Cancel(preview.Id));
        Assert.True(await started.WaitAsync(Limit));
        Assert.False(_queue.Cancel(apply.Id));
        finish.Release();
        await apply.Completion.Task.WaitAsync(Limit);
        Assert.Equal("Cancelled", preview.State);
        Assert.Equal("Done", apply.State);
    }
}
