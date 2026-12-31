using Fido2NetLib;
using Microsoft.AspNetCore.Http;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Signum.Authorization.Passkey;

public static class PasskeyServer
{
    /// <summary>Time the user has to answer the browser dialog.</summary>
    public static TimeSpan ChallengeValidity = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Relying party (domain the passkeys are bound to) and the origins accepted. By default taken from the request.
    /// Override it if the application is behind a reverse proxy that does not forward the host, or to accept passkeys of a parent domain.
    /// </summary>
    public static Func<HttpContext, Fido2Configuration> GetConfiguration = ctx => new Fido2Configuration
    {
        RPID = ctx.Request.Host.Host,
        RPName = Schema.Current.ApplicationName,
        Origins = new HashSet<string> { $"{ctx.Request.Scheme}://{ctx.Request.Host}" },
    };

    const int NonceSize = 12;
    const int TagSize = 16;

    static byte[] stateKey;

    public static void Start(string authTokenEncryptionKey)
    {
        var secret = Encoding.UTF8.GetBytes(authTokenEncryptionKey.DefaultToNull() ?? throw new ArgumentNullException("AuthTokenEncryptionKey is not set"));

        stateKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: Encoding.UTF8.GetBytes("Signum.Authorization.Passkey"));
    }

    /// <summary>
    /// The options of a ceremony (with the challenge) travel to the client and back encrypted and authenticated (AES-GCM),
    /// so nothing is written in the database for an anonymous request and it works with many servers.
    /// </summary>
    public static string Protect(PasskeyState state)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(state);

        var result = new byte[NonceSize + plain.Length + TagSize];
        RandomNumberGenerator.Fill(result.AsSpan(0, NonceSize));

        using var aes = new AesGcm(stateKey, TagSize);
        aes.Encrypt(result.AsSpan(0, NonceSize), plain, result.AsSpan(NonceSize, plain.Length), result.AsSpan(NonceSize + plain.Length, TagSize));

        return Base64Url.EncodeToString(result);
    }

    public static PasskeyState Unprotect(string? protectedState, PasskeyPurpose purpose)
    {
        PasskeyState? state = null;
        try
        {
            var bytes = Base64Url.DecodeFromChars(protectedState);
            var plain = new byte[bytes.Length - NonceSize - TagSize];

            using var aes = new AesGcm(stateKey, TagSize);
            aes.Decrypt(bytes.AsSpan(0, NonceSize), bytes.AsSpan(NonceSize, plain.Length), bytes.AsSpan(bytes.Length - TagSize), plain);

            state = JsonSerializer.Deserialize<PasskeyState>(plain);
        }
        catch (Exception e) when (e is not ApplicationException)
        {
        }

        if (state == null || state.Purpose != purpose || state.Expires < Clock.Now.ToUniversalTime())
            throw new ApplicationException(PasskeyMessage.ThePasskeyRequestHasExpiredPleaseTryAgain.NiceToString());

        return state;
    }
}

public enum PasskeyPurpose
{
    Register,
    Login,
}

public class PasskeyState
{
    public PasskeyPurpose Purpose { get; set; }
    public string OptionsJson { get; set; }
    public DateTime Expires { get; set; }
    public string? UserId { get; set; }
}

/// <summary>The passkey presented at login is not (or no longer) registered here.</summary>
public class UnknownPasskeyException(string message) : ApplicationException(message);
