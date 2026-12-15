namespace FileScope.Contracts;

public enum RevocationMode { OfflineCache, Online }

public enum SignatureStatus
{
    NotChecked, Valid, NoEmbeddedSignature, InvalidSignature, Untrusted,
    Expired, Revoked, RevocationUnknown, UnsupportedFormat, UnsupportedPlatform, CheckFailed
}

public sealed record CertificateInfo(
    string Publisher, string Subject, string Issuer, string SerialNumber,
    string ThumbprintSha1, string ThumbprintSha256,
    DateTimeOffset NotBefore, DateTimeOffset NotAfter, string SignatureAlgorithm);

public enum TimestampStatus { NotPresent, Unverified, Verified, Unreadable }

public sealed record SignatureTimestamp(DateTimeOffset? Time, TimestampStatus Status)
{
    public static SignatureTimestamp NotPresent { get; } = new(null, TimestampStatus.NotPresent);
    public static SignatureTimestamp Unreadable { get; } = new(null, TimestampStatus.Unreadable);
}

// Each file signature has a zero-based Windows index and its own signer timestamp.
public sealed record EmbeddedSignature(
    uint Index, SignatureStatus Status, CertificateInfo? Certificate,
    int? NativeStatusCode, string? Diagnostic, string DigestAlgorithm,
    SignatureTimestamp Timestamp);

public sealed record SignatureResult(
    SignatureStatus Status, RevocationMode RevocationMode,
    CertificateInfo? Certificate = null, int? NativeStatusCode = null,
    string? Diagnostic = null)
{
    // The original properties describe the primary signature for compatibility.
    // Each additional signature has its own independent verification result.
    public IReadOnlyList<EmbeddedSignature> Signatures { get; init; } = [];
    public static SignatureResult NotChecked { get; } =
        new(SignatureStatus.NotChecked, RevocationMode.OfflineCache);
}
