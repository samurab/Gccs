using System.Security.Cryptography;
using System.Text;

namespace Gccs.Domain.Identity;

// Provisioned out of band. The customer cannot supply the key, address or approval window.
public sealed record SingleOperatorPolicy(string PublicKey, string AlertEmail, string OwnerEmail,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt)
{
    public override string ToString() => "Single operator policy";

    public string Binding => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"single-owner-v1|{PublicKey}|{AlertEmail}|{OwnerEmail}|{StartsAt.UtcTicks}|{EndsAt.UtcTicks}")));

    public bool Valid
    {
        get
        {
            if (!IdentityLinkPlan.Canonical(AlertEmail) || !IdentityLinkPlan.Canonical(OwnerEmail) ||
                AlertEmail == OwnerEmail || EndsAt <= StartsAt ||
                EndsAt - StartsAt > IdentityLink.DecisionWindow || PublicKey is not { Length: 124 }) return false;
            try { using var key = OpenKey(); return key != null; }
            catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException) { return false; }
        }
    }

    private ECDsa? OpenKey()
    {
        var encoded = Convert.FromBase64String(PublicKey);
        var key = ECDsa.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(encoded, out var read);
            if (read == encoded.Length && key.ExportParameters(false).Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value
                && Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()) == PublicKey) return key;
        }
        catch { key.Dispose(); throw; }
        key.Dispose();
        return null;
    }

    public bool Open(DateTimeOffset now) => StartsAt <= now && now < EndsAt;

    public string Challenge(LinkEvent confirmation)
    {
        var p = confirmation.Plan;
        return $"FeDril-Owner-v1|{p.CaseId:D}|{p.TenantId:D}|{confirmation.MembershipId:D}|{p.WorkforceDirectoryId:D}|{p.OwnerId:D}|{p.CustomerDirectoryId:D}|{p.CustomerId:D}|{Binding}|{confirmation.Nonce}";
    }

    public bool Verify(LinkEvent confirmation, string? signature)
    {
        if (confirmation.Step != LinkStep.Confirmed || confirmation.Nonce is not { Length: 64 }
            || signature is not { Length: 88 }) return false;
        try
        {
            using var key = OpenKey();
            return key != null && key.VerifyData(Encoding.UTF8.GetBytes(Challenge(confirmation)),
                Convert.FromBase64String(signature), HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException) { return false; }
    }
}
