using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Membership.Core;

/// <summary>
/// AES-256-GCM. The person's id is authenticated along with the value, so one copied to another row
/// does not open. Format: v1.&lt;nonce, ciphertext and tag in base64&gt;; the version allows a new key.
/// </summary>
public sealed class PersonnummerSealer(IOptions<MembershipOptions> options)
{
    private const string Version = "v1.";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key = Convert.FromBase64String(options.Value.SealingKey);

    public string Seal(Personnummer personnummer, Guid personId)
    {
        var plain = Encoding.UTF8.GetBytes(personnummer.Digits);
        var output = new byte[NonceSize + plain.Length + TagSize];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plain, output.AsSpan(NonceSize, plain.Length), output.AsSpan(NonceSize + plain.Length), personId.ToByteArray());
        return Version + Convert.ToBase64String(output);
    }

    /// <summary>Throws when it was sealed with another key, or for another person.</summary>
    public Personnummer Open(string sealedValue, Guid personId)
    {
        if (!sealedValue.StartsWith(Version, StringComparison.Ordinal))
            throw new CryptographicException("Not a sealed value");
        var input = Convert.FromBase64String(sealedValue[Version.Length..]).AsSpan();
        var plain = new byte[input.Length - NonceSize - TagSize];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(input[..NonceSize], input[NonceSize..^TagSize], input[^TagSize..], plain, personId.ToByteArray());
        return Personnummer.Parse(Encoding.UTF8.GetString(plain)) ?? throw new CryptographicException("Not a personnummer");
    }
}
