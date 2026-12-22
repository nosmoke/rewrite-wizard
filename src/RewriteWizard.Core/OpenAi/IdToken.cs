using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RewriteWizard.Core.OpenAi;

/// <summary>Checks who signed in: the signature, issuer, audience, time and nonce of an ID token.</summary>
internal static class IdToken
{
    public static (string Subject, string? Email) Check(string token, string keySet, string issuer, string clientId, string nonce, DateTimeOffset now)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3) throw Bad();
            using var header = JsonDocument.Parse(Decode(parts[0]));
            if (Text(header.RootElement, "alg") != "RS256") throw Bad();
            using var keys = JsonDocument.Parse(keySet);
            var id = Text(header.RootElement, "kid");
            var key = keys.RootElement.GetProperty("keys").EnumerateArray().First(k => Text(k, "kty") == "RSA" && Text(k, "kid") == id);
            using var rsa = RSA.Create(new RSAParameters { Modulus = Decode(Text(key, "n")!), Exponent = Decode(Text(key, "e")!) });
            if (!rsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Decode(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw Bad();

            using var body = JsonDocument.Parse(Decode(parts[1]));
            var claims = body.RootElement;
            var audience = claims.GetProperty("aud");
            var forUs = audience.ValueKind == JsonValueKind.Array
                ? audience.EnumerateArray().Any(a => a.GetString() == clientId) && (audience.GetArrayLength() == 1 || Text(claims, "azp") == clientId)
                : audience.GetString() == clientId;
            // A few minutes of slack, for a clock that is a little off.
            var expired = DateTimeOffset.FromUnixTimeSeconds(claims.GetProperty("exp").GetInt64()) < now.AddMinutes(-5);
            if (!forUs || expired || Text(claims, "iss") != issuer || Text(claims, "nonce") != nonce) throw Bad();
            return (Text(claims, "sub") ?? throw Bad(), Text(claims, "email"));
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException or CryptographicException or ArgumentNullException)
        {
            throw Bad(e);
        }
    }

    private static AiException Bad(Exception? e = null) => new(Tr("The ChatGPT sign-in could not be verified. Check that your PC's clock is right, then try again."), e);

    private static string? Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static byte[] Decode(string text) => System.Buffers.Text.Base64Url.DecodeFromChars(text);
}
