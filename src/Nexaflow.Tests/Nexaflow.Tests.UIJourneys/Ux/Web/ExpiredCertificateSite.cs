using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>A site on this machine whose certificate has expired, so what a browser makes of one needs no network.</summary>
internal sealed class ExpiredCertificateSite : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _closing = new();
    private readonly X509Certificate2 _certificate = Expired();
    private readonly byte[] _answer;

    /// <param name="heading">What its one page says.</param>
    public ExpiredCertificateSite(string heading)
    {
        var page = Encoding.UTF8.GetBytes($"<html><head><title>Expired</title></head><body><h1>{heading}</h1></body></html>");
        _answer = [.. Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\nConnection: close\r\n\r\n"), .. page];
        _listener.Start();
        _ = AcceptAsync();
    }

    /// <summary>Its host and port, as the address bar shows them.</summary>
    public string Authority => $"localhost:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public string Address => $"https://{Authority}/";

    public void Dispose()
    {
        _closing.Cancel();
        _listener.Dispose();
        _certificate.Dispose();
        _closing.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true) _ = AnswerAsync(await _listener.AcceptTcpClientAsync(_closing.Token));
        }
        catch (Exception closed) when (closed is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task AnswerAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using var secure = new SslStream(client.GetStream());
                await secure.AuthenticateAsServerAsync(_certificate);
                var asked = new byte[8192];
                if (await secure.ReadAsync(asked) == 0) return;
                await secure.WriteAsync(_answer);
                await secure.ShutdownAsync();
            }
            catch (Exception refused) when (refused is IOException or System.Security.Authentication.AuthenticationException or ObjectDisposedException) { }
        }
    }

    private static X509Certificate2 Expired()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddDays(-1));
        // Read back with its key, which Windows' TLS does not take from a certificate made in memory.
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);
    }
}
