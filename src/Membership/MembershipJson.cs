using System.Text.Json.Serialization;
using Fff.Platform.Membership.Core;
using Fff.Platform.Membership.Endpoints;

namespace Fff.Platform.Membership;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ReceiptPayload))]
[JsonSerializable(typeof(OfferResponse))]
[JsonSerializable(typeof(QuoteRequest))]
[JsonSerializable(typeof(QuoteResponse))]
[JsonSerializable(typeof(SignupForm))]
[JsonSerializable(typeof(SignupResponse))]
public sealed partial class MembershipJson : JsonSerializerContext;
