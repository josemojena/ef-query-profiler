using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Channels;
using EFQueryProfiler.Api;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Capture;

/// <summary>
/// Sends this process's profiles to the panel of another app, with <see cref="QueryProfilerOptions.SendTo"/>.
/// A queue that drops its oldest when full, and one attempt at a time: a panel that is slow or not
/// there never holds up the work.
/// </summary>
internal sealed class ProfileSender(
    ProfileLimits limits,
    TimeProvider time,
    IOptions<QueryProfilerOptions> options,
    ILogger<ProfileSender> logger) : IDisposable
{
    private const int Attempts = 3;
    private const int Queued = 64;
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(200);
    /// <summary>How long a process that ends waits for what it still has to send.</summary>
    private static readonly TimeSpan Ending = TimeSpan.FromSeconds(2);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, int> _revisions = [];
    private readonly Dictionary<ProfileRecorder, int> _running = [];
    private readonly CancellationTokenSource _stopping = new();
    private Channel<(Profile Profile, int Revision)>? _queue;
    private HttpClient? _client;
    private ITimer? _snapshots;
    private Task? _loop;
    private int _pending;
    private string? _lastDelivered;
    private bool _warned;

    public string? PanelUrl { get; private set; }

    public void Start()
    {
        var settings = options.Value;
        if (settings.SendTo is null || _client is not null)
            return;
        if (settings.ReceiverKey is null)
            throw new InvalidOperationException("SendTo needs ReceiverKey: the key of the panel it sends to.");

        PanelUrl = settings.SendTo.TrimEnd('/');
        _client = new HttpClient(settings.SendHandler ?? new SocketsHttpHandler(), disposeHandler: settings.SendHandler is null)
        {
            BaseAddress = new Uri(PanelUrl + "/"),
            Timeout = AttemptTimeout,
        };
        _queue = Channel.CreateBounded<(Profile, int)>(
            new BoundedChannelOptions(Queued) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            _ => Interlocked.Decrement(ref _pending));
        _loop = Task.Run(SendAllAsync);
        _snapshots = time.CreateTimer(_ => SendSnapshots(), null, limits.SnapshotEvery, limits.SnapshotEvery);
    }

    /// <summary>Queues a profile; one with a token sent before goes with the next revision.</summary>
    public void Send(Profile profile)
    {
        if (_queue is null)
            return;
        lock (_lock)
            Enqueue(profile);
    }

    /// <summary>A script or a task that may run long: snapshots of it go while it grows.</summary>
    public void Watch(ProfileRecorder recorder)
    {
        if (_queue is null)
            return;
        lock (_lock)
            _running[recorder] = 0;
    }

    public void Unwatch(ProfileRecorder recorder)
    {
        lock (_lock)
            _running.Remove(recorder);
    }

    /// <summary>Waits, a short while, for the queue to empty; says where the profile went, if it did.</summary>
    public string? Flush(string token)
    {
        if (_queue is null)
            return null;
        var started = Stopwatch.GetTimestamp();
        while (Volatile.Read(ref _pending) > 0 && Stopwatch.GetElapsedTime(started) < Ending)
            Thread.Sleep(10);
        return Volatile.Read(ref _lastDelivered) == token ? $"{PanelUrl}/{token}" : null;
    }

    public void Dispose()
    {
        _snapshots?.Dispose();
        if (_queue is null)
            return;
        Flush("");
        _queue.Writer.TryComplete();
        _stopping.Cancel();
        _client?.Dispose();
    }

    private void Enqueue(Profile profile)
    {
        var revision = _revisions.GetValueOrDefault(profile.Token) + 1;
        if (profile.Outcome == ProfileOutcome.Running)
            _revisions[profile.Token] = revision;
        else
            _revisions.Remove(profile.Token);
        Interlocked.Increment(ref _pending);
        if (!_queue!.Writer.TryWrite((profile, revision)))
            Interlocked.Decrement(ref _pending);
    }

    private void SendSnapshots()
    {
        lock (_lock)
            foreach (var (recorder, sent) in _running.ToList())
                if (recorder.Changes != sent)
                {
                    _running[recorder] = recorder.Changes;
                    Enqueue(recorder.Snapshot());
                }
    }

    private async Task SendAllAsync()
    {
        try
        {
            await foreach (var (profile, revision) in _queue!.Reader.ReadAllAsync(_stopping.Token))
            {
                try
                {
                    await DeliverAsync(profile, revision);
                }
                finally
                {
                    Interlocked.Decrement(ref _pending);
                }
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
        }
    }

    private async Task DeliverAsync(Profile profile, int revision)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new ProfileUpload(ProfileUpload.CurrentSchema, revision, profile), ProfileJson.Default.ProfileUpload);
        string? failure = null;
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "api/profiles")
                {
                    Content = new ByteArrayContent(body) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } },
                };
                request.Headers.Add(LocalOnlyFilter.ActionHeader, "1");
                request.Headers.Add(ProfileReceiver.KeyHeader, options.Value.ReceiverKey);
                using var response = await _client!.SendAsync(request, _stopping.Token);
                if (response.IsSuccessStatusCode)
                {
                    Volatile.Write(ref _lastDelivered, profile.Token);
                    _warned = false;
                    return;
                }
                failure = $"it answered {(int)response.StatusCode}";
                // A wrong key or a profile it refuses does not get better with another try.
                if ((int)response.StatusCode < 500)
                    break;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !_stopping.IsCancellationRequested)
            {
                failure = exception.Message;
            }
            if (attempt < Attempts)
                await Task.Delay(Retry * attempt, time, _stopping.Token);
        }
        if (!_warned)
        {
            _warned = true;
            logger.LogWarning("The query profiler could not send profiles to {Panel}: {Failure}.", PanelUrl, failure);
        }
    }
}
