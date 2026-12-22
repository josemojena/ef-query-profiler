using System.Collections.Frozen;
using System.Data.Common;
using System.Diagnostics;
using EFQueryProfiler.Privacy;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace EFQueryProfiler.Capture;

internal sealed class EfCoreCommandObserver(
    ProfileContext profiles,
    OutsideProfiles outside,
    ProfileLimits limits,
    SourceOrigin origins,
    ILogger<EfCoreCommandObserver> logger)
    : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private static readonly FrozenSet<string> ObservedEvents = new[]
    {
        RelationalEventId.CommandExecuting,
        RelationalEventId.CommandExecuted,
        RelationalEventId.CommandError,
        RelationalEventId.CommandCanceled,
        RelationalEventId.DataReaderClosing,
        RelationalEventId.DataReaderDisposing,
        CoreEventId.QueryIterationFailed,
        CoreEventId.QueryCanceled,
        CoreEventId.SaveChangesStarting,
        RelationalEventId.ConnectionOpening,
        RelationalEventId.ConnectionClosed,
    }.Select(id => id.Name!).ToFrozenSet();

    private readonly Lock _lock = new();
    private readonly List<IDisposable> _subscriptions = [];
    private IDisposable? _allListeners;
    private bool _disposed;

    public bool Started => _allListeners is not null;

    public void Start() => _allListeners ??= DiagnosticListener.AllListeners.Subscribe(this);

    public void OnNext(DiagnosticListener listener)
    {
        if (listener.Name != DbLoggerCategory.Name)
            return;

        lock (_lock)
        {
            // The filter must not depend on the current profile: EF Core remembers a "no" for a second and skips its events.
            if (!_disposed)
                _subscriptions.Add(listener.Subscribe(this, ObservedEvents.Contains));
        }
    }

    public void OnNext(KeyValuePair<string, object?> diagnostic)
    {
        // Once any subscriber in the process wants an event, every subscriber gets it.
        if (!ObservedEvents.Contains(diagnostic.Key))
            return;
        try
        {
            var recorder = profiles.Current ?? (profiles.Claimed ? null : outside.For(diagnostic.Value));
            if (recorder is not null)
                Record(recorder, diagnostic.Key, diagnostic.Value);
        }
        catch (Exception exception)
        {
            // Throwing from here would surface inside the application's own query.
            logger.LogWarning(exception, "The query profiler could not record {Event}.", diagnostic.Key);
        }
    }

    private void Record(ProfileRecorder recorder, string eventName, object? payload)
    {
        switch (payload)
        {
            case CommandExecutedEventData e:
                End(e, QueryOutcome.Completed, changedRows: e.ExecuteMethod == DbCommandMethod.ExecuteNonQuery && e.Result is int changed && changed >= 0 ? changed : null);
                if (e.Result is DbDataReader)
                    recorder.ReaderOpened(e.CommandId, e.Context?.GetType());
                break;
            case CommandErrorEventData e:
                End(e, QueryOutcome.Failed, RecordError.From(e.Exception));
                recorder.FailedToExecute(e.ExecuteMethod, e.CommandSource, e.Exception);
                break;
            case CommandEndEventData e when eventName == RelationalEventId.CommandCanceled.Name:
                End(e, QueryOutcome.Cancelled);
                recorder.FailedToExecute(e.ExecuteMethod, e.CommandSource, null);
                break;
            case DbContextTypeErrorEventData e when eventName == CoreEventId.QueryIterationFailed.Name:
                recorder.ReadingStopped(e.ContextType, QueryOutcome.Failed, e.Exception);
                break;
            case DbContextTypeEventData e when eventName == CoreEventId.QueryCanceled.Name:
                recorder.ReadingStopped(e.ContextType, QueryOutcome.Cancelled, null);
                break;
            case DataReaderClosingEventData e:
                recorder.ReaderClosed(e.CommandId, ReaderEnd.Of(e.DataReader, e.ReadCount, e.RecordsAffected));
                break;
            case CommandEventData e when eventName == RelationalEventId.CommandExecuting.Name:
                // EF Core's duration started before this event: the start is taken before the capture's own cost.
                var startMs = recorder.ElapsedMs;
                recorder.BeginCommand(
                    e.CommandId, Capture(e), e.ExecuteMethod, e.CommandSource, e.ConnectionId,
                    origins.Capture() ?? origins.FromTag(e.Command.CommandText), QueryProfiler.CurrentOperation, e.Context, startMs);
                break;
            case DbContextEventData { Context: { } context } when eventName == CoreEventId.SaveChangesStarting.Name:
                recorder.SaveChangesStarting(context, origins.Capture());
                break;
            case ConnectionEventData e when eventName == RelationalEventId.ConnectionOpening.Name:
                recorder.ConnectionOpening(e.ConnectionId, origins.Capture());
                break;
            case ConnectionEndEventData e when eventName == RelationalEventId.ConnectionClosed.Name:
                recorder.ConnectionClosed(e.ConnectionId);
                break;
            case DataReaderDisposingEventData e:
                recorder.UpdateCommand(e.CommandId, command => command with { ReadMs = e.Duration.TotalMilliseconds });
                break;
        }

        void End(CommandEndEventData e, QueryOutcome outcome, RecordError? error = null, int? changedRows = null) =>
            recorder.UpdateCommand(e.CommandId, command => command with
            {
                Outcome = outcome,
                DurationMs = e.Duration.TotalMilliseconds,
                Error = error,
                ChangedRows = changedRows,
            });
    }

    private CommandText Capture(CommandEventData e) =>
        CommandText.Capture(
            e.Command.CommandText,
            e.LogCommandText,
            [.. e.Command.Parameters.Cast<DbParameter>().Select(p => new CommandParameter(p.ParameterName, p.Value))],
            e.LogParameterValues,
            limits.SqlLength);

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose()
    {
        _allListeners?.Dispose();
        lock (_lock)
        {
            _disposed = true;
            _subscriptions.ForEach(subscription => subscription.Dispose());
            _subscriptions.Clear();
        }
    }
}
