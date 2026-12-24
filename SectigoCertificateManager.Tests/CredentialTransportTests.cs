using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace SectigoCertificateManager.Tests;

/// <summary>Credentials stay on the server they were configured for.</summary>
public sealed class CredentialTransportTests {
    [Fact]
    public void RefusesToSendThePasswordOverPlainHttp() {
        Assert.Throws<ArgumentException>(() => Config("http://sectigo.example/api"));
        Assert.Equal("http://127.0.0.1:8080", Config("http://127.0.0.1:8080").BaseUrl);
    }

    [Fact]
    public async Task DoesNotRepeatThePasswordToTheTargetOfARedirect() {
        var redirecting = new TcpListener(IPAddress.Loopback, 0);
        var target = new TcpListener(IPAddress.Loopback, 0);
        redirecting.Start();
        target.Start();
        try {
            int targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
            Task<string> first = AnswerAsync(redirecting, $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{targetPort}/\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            Task<string> second = AnswerAsync(target, "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            using var client = new SectigoClient(Config($"http://127.0.0.1:{((IPEndPoint)redirecting.LocalEndpoint).Port}/"));

            await Assert.ThrowsAsync<ApiException>(() => client.GetAsync("v1/test"));

            Assert.Contains("password: secret", await first);
            Assert.False(second.IsCompleted);
        } finally {
            redirecting.Stop();
            target.Stop();
        }
    }

    private static ApiConfig Config(string baseUrl) => new(baseUrl, "user", "secret", "customer", ApiVersion.V25_6, retryCount: 1);

    private static async Task<string> AnswerAsync(TcpListener listener, string response) {
        try {
            using TcpClient client = await listener.AcceptTcpClientAsync();
            using NetworkStream stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            var request = new StringBuilder();
            string? line;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync())) {
                request.AppendLine(line);
            }

            byte[] bytes = Encoding.ASCII.GetBytes(response);
            await stream.WriteAsync(bytes, 0, bytes.Length);
            return request.ToString();
        } catch (Exception ex) when (ex is ObjectDisposedException or SocketException) {
            return string.Empty;
        }
    }
}
