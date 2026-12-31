using System.Text.Json.Serialization;
using SleekHub.Core.Games;

namespace SleekHub.Core.Data;

/// <summary>Reading and writing prepared while building, for the two kinds that are read at every start. Same text as without it.</summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(IReadOnlyList<Recording.ClipSound>))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(LaunchSpec))]
[JsonSerializable(typeof(Look))]
public sealed partial class Json : JsonSerializerContext;
