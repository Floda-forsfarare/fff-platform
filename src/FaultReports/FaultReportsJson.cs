using System.Text.Json.Serialization;
using Fff.Platform.FaultReports.Core;
using Fff.Platform.FaultReports.Endpoints;

namespace Fff.Platform.FaultReports;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FaultReportMailPayload))]
[JsonSerializable(typeof(FaultReportsResponse))]
[JsonSerializable(typeof(FaultReportCreatedResponse))]
public sealed partial class FaultReportsJson : JsonSerializerContext;
