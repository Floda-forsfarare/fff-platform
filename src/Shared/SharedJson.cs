using System.Text.Json.Serialization;

namespace Fff.Platform.Shared;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ErrorResponse))]
public sealed partial class SharedJson : JsonSerializerContext;
