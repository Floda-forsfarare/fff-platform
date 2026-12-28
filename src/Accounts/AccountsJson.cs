using System.Text.Json.Serialization;
using Fff.Platform.Accounts.Core;
using Fff.Platform.Accounts.Endpoints;

namespace Fff.Platform.Accounts;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LoginCodePayload))]
[JsonSerializable(typeof(LoginCodeRequest))]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(PasswordLoginRequest))]
[JsonSerializable(typeof(PasswordRequest))]
[JsonSerializable(typeof(SecondFactorRequest))]
[JsonSerializable(typeof(AuthenticatorResponse))]
[JsonSerializable(typeof(RecoveryCodesResponse))]
[JsonSerializable(typeof(MeResponse))]
public sealed partial class AccountsJson : JsonSerializerContext;
