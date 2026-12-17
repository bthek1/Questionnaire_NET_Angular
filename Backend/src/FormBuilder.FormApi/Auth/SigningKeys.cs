using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace FormBuilder.FormApi.Auth;

// A P-256 key that signs access tokens. Id is the `kid` of its tokens.
public class SigningKey
{
    public string Id { get; set; } = "";
    // SubjectPublicKeyInfo, base64.
    public string PublicKey { get; set; } = "";
    // ECPrivateKey encrypted with Data Protection, base64. The database alone cannot sign a token.
    public string PrivateKey { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    // Tokens are signed with the newest key whose time has come. Before that it is only published.
    public DateTime SignsFrom { get; set; }
}

// Rotation: a new key is published PublishLead before it signs, so every validator has it before a
// token signed with it arrives. The old key stays published until its last token has expired.
// Keys are made on demand, at the first token or key request that needs one, so no timer runs.
public sealed class SigningKeys(AuthDbContext db, IDataProtectionProvider protection, TimeProvider time)
{
    public static readonly TimeSpan RotateAfter = TimeSpan.FromDays(30);

    // Longer than validators keep the keys (AccessTokenAuth.KeyRefresh).
    public static readonly TimeSpan PublishLead = TimeSpan.FromHours(1);

    // Keys retired this long ago are deleted with the next rotation.
    private static readonly TimeSpan KeepRetired = TimeSpan.FromDays(1);

    private readonly IDataProtector _protector = protection.CreateProtector("FormBuilder.SigningKeys");

    // What validators must know: the keys that sign or will sign, and the retired ones whose tokens may still be valid.
    public async Task<List<SigningKey>> PublishedAsync(CancellationToken ct = default)
    {
        var keys = await CurrentAsync(ct);
        // After CurrentAsync, so that a key it just made counts.
        var now = time.GetUtcNow().UtcDateTime;
        return [.. keys.Where(k => RetiresAt(k, keys) is not { } retired || retired > now).OrderBy(k => k.SignsFrom)];
    }

    public async Task<SigningCredentials> SignerAsync(CancellationToken ct = default)
    {
        var keys = await CurrentAsync(ct);
        var key = Signer(keys, time.GetUtcNow().UtcDateTime)!;
        var ecdsa = ECDsa.Create();
        ecdsa.ImportECPrivateKey(_protector.Unprotect(Convert.FromBase64String(key.PrivateKey)), out _);
        return new SigningCredentials(new ECDsaSecurityKey(ecdsa) { KeyId = key.Id }, SecurityAlgorithms.EcdsaSha256);
    }

    // The keys after any rotation that is due.
    private async Task<List<SigningKey>> CurrentAsync(CancellationToken ct)
    {
        var keys = await db.SigningKeys.AsNoTracking().ToListAsync(ct);
        if (!RotationDue(keys)) return keys;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Two instances could otherwise both add a key at the same moment.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('signing_keys'))", ct);
        keys = await db.SigningKeys.AsNoTracking().ToListAsync(ct);
        if (RotationDue(keys))
        {
            var now = time.GetUtcNowMicros();
            // The first key signs at once: no validator can hold a token yet.
            var key = Create(now, Signer(keys, now) is null ? now : now + PublishLead);
            db.SigningKeys.Add(key);
            keys.Add(key);
            var gone = keys.Where(k => RetiresAt(k, keys) is { } retired && retired < now - KeepRetired).ToList();
            db.SigningKeys.RemoveRange(gone);
            keys.RemoveAll(gone.Contains);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return keys;
    }

    private bool RotationDue(List<SigningKey> keys)
    {
        var now = time.GetUtcNow().UtcDateTime;
        return Signer(keys, now) is null || keys.Max(k => k.SignsFrom) <= now - RotateAfter;
    }

    private static SigningKey? Signer(List<SigningKey> keys, DateTime now) =>
        keys.Where(k => k.SignsFrom <= now).OrderByDescending(k => k.SignsFrom).ThenByDescending(k => k.Id).FirstOrDefault();

    // A key stops signing when the next one starts. Its last token expires one lifetime later.
    public static DateTime? RetiresAt(SigningKey key, IEnumerable<SigningKey> keys) =>
        keys.Where(k => k.SignsFrom > key.SignsFrom).Select(k => (DateTime?)k.SignsFrom).Min() + AccessToken.Lifetime;

    private SigningKey Create(DateTime now, DateTime signsFrom)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new SigningKey
        {
            Id = Guid.CreateVersion7().ToString("N"),
            PublicKey = Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()),
            PrivateKey = Convert.ToBase64String(_protector.Protect(ecdsa.ExportECPrivateKey())),
            CreatedAt = now,
            SignsFrom = signsFrom,
        };
    }
}
