// One-purpose servers on 127.0.0.1 for the certificate and authentication rows. They exist
// only in this harness. The certificate is made in memory and trusted nowhere, unless the disposable
// Sandbox hands over one that it made and trusts itself (scripts/sandbox/sandbox-run.ps1).
using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Threading;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace Ridge.Shell.Live;

internal sealed class Loopback : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2? certificate;

    private readonly bool wantsClientCertificate;
    private int connections;

    /// <summary>How many times anything opened a connection here.</summary>
    public int Connections => Volatile.Read(ref connections);

    private int handshakes;

    /// <summary>How many TLS handshakes finished on this side.</summary>
    public int Handshakes => Volatile.Read(ref handshakes);

    private int received;

    /// <summary>How many client certificates arrived. None may: the application refuses to send one.</summary>
    public int ClientCertificates => Volatile.Read(ref received);

    /// <param name="serverCertificate">A certificate file to serve with, instead of making one.</param>
    public Loopback(bool tls, bool clientCertificate = false, string? serverCertificate = null)
    {
        wantsClientCertificate = clientCertificate;
        if (tls && serverCertificate is not null)
        {
            certificate = X509CertificateLoader.LoadPkcs12FromFile(serverCertificate, null);
        }
        else if (tls)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
        }
        listener.Start();
        _ = Accept();
    }

    public string Page => $"{(certificate is null ? "http" : "https")}://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/index.html";

    private async Task Accept()
    {
        while (true)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(); }
            catch (Exception error) when (error is SocketException or ObjectDisposedException) { return; }
            Interlocked.Increment(ref connections);
            _ = Serve(client);
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                Stream stream = client.GetStream();
                if (certificate is not null)
                {
                    var secure = new SslStream(stream);
                    await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = certificate,
                        ClientCertificateRequired = wantsClientCertificate,
                        RemoteCertificateValidationCallback = (_, offered, _, _) =>
                        {
                            if (offered is not null) Interlocked.Increment(ref received);
                            return true;
                        },
                    });
                    Interlocked.Increment(ref handshakes);
                    stream = secure;
                }
                _ = await stream.ReadAsync(new byte[4096]);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    "HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"synthetic\"\r\n" +
                    "Content-Length: 0\r\nConnection: close\r\n\r\n"));
            }
            catch (Exception error) when (error is IOException or System.Security.Authentication.AuthenticationException)
            {
                // The engine drops the handshake when it refuses the certificate.
            }
        }
    }

    public void Dispose()
    {
        listener.Stop();
        certificate?.Dispose();
    }
}
