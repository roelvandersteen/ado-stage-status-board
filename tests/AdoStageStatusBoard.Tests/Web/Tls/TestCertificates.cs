using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AdoStageStatusBoard.Tests.Web.Tls;

/// <summary>Creates throwaway certificates for trust-store and chain tests.</summary>
internal static class TestCertificates
{
    public static X509Certificate2 CreateRootCa(string subject, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest request = NewRequest(subject, key, isCa: true);
        return request.CreateSelfSigned(notBefore, notAfter);
    }

    public static X509Certificate2 CreateSelfSignedLeaf(string subject, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return NewRequest(subject, key, isCa: false).CreateSelfSigned(notBefore, notAfter);
    }

    /// <summary>A CA certificate signed by <paramref name="issuer" />, which must have a private key.</summary>
    public static X509Certificate2 CreateIssuedCa(string subject, X509Certificate2 issuer, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa issuerKey = issuer.GetECDsaPrivateKey()!;
        var generator = X509SignatureGenerator.CreateForECDsa(issuerKey);
        return NewRequest(subject, key, isCa: true).Create(issuer.SubjectName, generator, notBefore, notAfter, [1, 2, 3, 4]);
    }

    private static CertificateRequest NewRequest(string subject, ECDsa key, bool isCa)
    {
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
        if (isCa)
        {
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        }

        return request;
    }
}
