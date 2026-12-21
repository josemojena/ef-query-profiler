using System.Runtime.CompilerServices;
using EFQueryProfiler.Output;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Capture;

/// <summary>
/// Records the queries made outside any request or task: everything until the app serves, as one
/// profile, its startup, or its whole run if it never serves; from then on, in bursts that end once
/// nothing has run for a while.
/// </summary>
internal sealed class OutsideProfiles(
    ProfileContext profiles,
    ProfileKeeper keeper,
    ProfileTerminal terminal,
    ProfileSender sender,
    ProfileLimits limits,
    TimeProvider time,
    IHostEnvironment environment,
    IOptions<QueryProfilerOptions> options) : IDisposable
{
    private readonly Lock _lock = new();
    private readonly ConditionalWeakTable<IDbContextOptions, StrongBox<bool>> _owned = new();
    private volatile bool _started;
    private bool _serving;
    private bool _closed;
    private ProfileRecorder? _open;
    private ITimer? _idle;

    public void Start()
    {
        lock (_lock)
        {
            if (_started || _closed)
                return;
            _started = true;
        }
        // A console app may end without disposing its host.
        AppDomain.CurrentDomain.ProcessExit += Exiting;
    }

    /// <summary>The profile an event of EF Core goes to, when no request or task claims it.</summary>
    public ProfileRecorder? For(object? payload)
    {
        if (!_started)
            return null;
        switch (payload)
        {
            case DbContextEventData { Context: { } context } when Owns(context):
                return Open();
            // These name the context's type only: they can only end what is already open.
            case DbContextTypeEventData:
                lock (_lock)
                    return _open;
            default:
                return null;
        }
    }

    /// <summary>The app serves now: it listens, or runs its first task. What ran before was its startup.</summary>
    public void Serve()
    {
        ProfileRecorder? startup;
        lock (_lock)
        {
            if (!_started || _serving)
                return;
            _serving = true;
            startup = _open;
            _open = null;
        }
        if (startup is not null)
        {
            sender.Unwatch(startup);
            startup.Kind = ProfileKind.Startup;
            Finish(startup);
        }
    }

    /// <summary>The process ends: a script's whole run goes to the terminal; a last burst, to the history.</summary>
    public void Close()
    {
        ProfileRecorder? last;
        bool script;
        lock (_lock)
        {
            if (_closed)
                return;
            _closed = true;
            last = _open;
            _open = null;
            script = _started && !_serving;
            _idle?.Dispose();
        }
        AppDomain.CurrentDomain.ProcessExit -= Exiting;
        if (last is null)
            return;
        sender.Unwatch(last);
        if (last.Empty)
            return;
        if (script)
        {
            var profile = keeper.Keep(last.Complete(ProfileOutcome.Completed));
            // The process ends after this: the profile must leave before.
            terminal.WriteRun(profile, sender.PanelUrl is null ? null : sender.Flush(profile.Token) ?? $"not sent: no panel answered at {sender.PanelUrl}");
        }
        else
            Finish(last);
    }

    public void Dispose() => Close();

    private void Exiting(object? sender, EventArgs e) => Close();

    // Other apps in the process, such as tests, raise the same events: only a context this app's services made is its own.
    private bool Owns(DbContext context)
    {
        var contextOptions = context.GetService<IDbContextOptions>();
        return _owned.GetValue(contextOptions, owned =>
        {
            try
            {
                var app = owned.FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;
                return new StrongBox<bool>(app?.GetService(typeof(ProfileContext)) == profiles);
            }
            catch (ObjectDisposedException)
            {
                return new StrongBox<bool>(false);
            }
        }).Value;
    }

    private ProfileRecorder? Open()
    {
        lock (_lock)
        {
            if (_closed)
                return null;
            if (_open is null)
            {
                _open = _serving
                    ? new ProfileRecorder(ProfileKind.Background, "", "", limits, time) { Measures = options.Value.MeasurePlans }
                    : new ProfileRecorder(ProfileKind.Script, "", environment.ApplicationName, limits, time) { Measures = options.Value.MeasurePlans };
                if (!_serving)
                    sender.Watch(_open);
            }
            if (_serving)
                Settle();
            return _open;
        }
    }

    // A burst lasts while events come, or while a query it started still runs.
    private void Settle() =>
        (_idle ??= time.CreateTimer(_ => Idle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan))
            .Change(limits.BackgroundIdle, Timeout.InfiniteTimeSpan);

    private void Idle()
    {
        ProfileRecorder done;
        lock (_lock)
        {
            if (_open is null || _closed)
                return;
            if (_open.Running)
            {
                Settle();
                return;
            }
            done = _open;
            _open = null;
        }
        Finish(done);
    }

    private void Finish(ProfileRecorder recorder)
    {
        if (recorder.Empty)
            return;
        if (recorder.Kind == ProfileKind.Background)
            recorder.Url = recorder.FirstLine() ?? "";
        keeper.Keep(recorder.Complete(ProfileOutcome.Completed));
    }
}
