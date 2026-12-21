using System.Text.Json;
using System.Text.Json.Nodes;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Tests.Storage;

public sealed class ProfileJsonTests
{
    [Fact]
    public void A_profile_serializes_in_the_query_profiler_schema()
    {
        var time = new FakeTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(1_766_000_000_000));
        var recorder = Recorders.Create(time: time);
        var id = Guid.NewGuid();
        time.Advance(TimeSpan.FromMilliseconds(1.5));
        recorder.BeginCommand(id, "SELECT 1", DbCommandMethod.ExecuteReader, CommandSource.LinqQuery);
        recorder.UpdateCommand(id, c => c with { Outcome = QueryOutcome.Completed, DurationMs = 0.4567 });
        time.Advance(TimeSpan.FromMilliseconds(2));
        var context = new DefaultHttpContext { Response = { StatusCode = 201 } };

        var json = JsonSerializer.Serialize(recorder.Complete(context, ProfileOutcome.Completed), ProfileJson.Default.Profile);

        var expected = $$"""
            {
              "schemaVersion": 1,
              "token": "{{recorder.Token}}",
              "kind": "api",
              "request": { "method": "GET", "url": "/" },
              "response": { "status": 201 },
              "outcome": "completed",
              "startedAt": 1766000000000,
              "durationMs": 3.5,
              "framework": { "name": "aspnetcore", "version": "{{Environment.Version}}" },
              "operations": [],
              "queries": [
                {
                  "id": "q_1",
                  "sql": "SELECT 1",
                  "params": [],
                  "fingerprint": "{{SqlShape.Fingerprint("SELECT 1")}}",
                  "startMs": 1.5,
                  "durationMs": 0.46,
                  "outcome": "completed"
                }
              ],
              "warnings": [],
              "summary": { "queryCount": 1, "dbTimeMs": 0.46, "operationCount": 0, "errorCount": 0 }
            }
            """;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(json)), json);
    }
}
