using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Api;

namespace EFQueryProfiler.Storage;

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(ProfileListItem[]))]
[JsonSerializable(typeof(ProfileListItem))]
[JsonSerializable(typeof(StreamReady))]
[JsonSerializable(typeof(StreamCleared))]
[JsonSerializable(typeof(ProfilerStats))]
[JsonSerializable(typeof(ProfilerMeta))]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(Dictionary<string, N1Fix>))]
[JsonSerializable(typeof(Dictionary<string, ImmutableArray<Finding>>))]
[JsonSerializable(typeof(QueryAnalysis))]
[JsonSerializable(typeof(IndexTrial))]
[JsonSerializable(typeof(SessionAnalysis))]
[JsonSerializable(typeof(TrialRequest))]
[JsonSerializable(typeof(ProfileUpload))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(PageRequest))]
[JsonSerializable(typeof(PageCreated))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
[JsonSerializable(typeof(ImmutableArray<object?>))]
internal sealed partial class ProfileJson : JsonSerializerContext;
