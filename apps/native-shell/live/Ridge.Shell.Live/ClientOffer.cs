using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Ridge.Shell.Live;

/// <summary>
/// A throwaway client certificate in the test user's personal store, removed when disposed. An engine
/// with nothing to send may go on without asking, and then the rule would not run. The personal store
/// holds identities, not trust.
/// </summary>
internal sealed class ClientOffer : IDisposable
{
    private readonly X509Certificate2 certificate;

    public ClientOffer()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Ridge synthetic client", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], critical: false));
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(2));
        certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null,
            X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet);
        Use(store => store.Add(certificate));
    }

    public void Dispose()
    {
        Use(store => store.Remove(certificate));
        using (var key = certificate.GetRSAPrivateKey() as RSACng) key?.Key.Delete();
        certificate.Dispose();
    }

    private static void Use(Action<X509Store> change)
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        change(store);
    }
}
