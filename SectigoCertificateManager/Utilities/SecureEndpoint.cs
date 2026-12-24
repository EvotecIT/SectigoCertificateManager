namespace SectigoCertificateManager.Utilities;

using System;
using System.Net.Http;

/// <summary>
/// Keeps credentials on the server they were configured for.
/// </summary>
internal static class SecureEndpoint {
    /// <summary>Requires HTTPS for a remote server. Plain HTTP is accepted for this computer only.</summary>
    /// <param name="url">Absolute address of the API.</param>
    /// <param name="parameterName">Name reported when the address is refused.</param>
    public static string RequireHttps(string url, string parameterName) {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !uri.IsLoopback) {
            throw new ArgumentException($"The address must use HTTPS because the password or token is sent with every request: {url}", parameterName);
        }

        return url;
    }

    /// <summary>
    /// Creates a handler that does not follow redirects. A redirect would repeat the <c>login</c> and
    /// <c>password</c> headers, or the client secret in the body, to whichever server it names.
    /// </summary>
    public static HttpClientHandler CreateHandler() => new() { AllowAutoRedirect = false };
}
