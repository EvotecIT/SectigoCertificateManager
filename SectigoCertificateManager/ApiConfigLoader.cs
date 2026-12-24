namespace SectigoCertificateManager;

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

/// <summary>
/// Provides helpers for loading <see cref="ApiConfig"/> from environment variables or a JSON file.
/// </summary>
public static class ApiConfigLoader {
    private static readonly ConcurrentDictionary<string, object> s_tokenPathLocks = new(StringComparer.OrdinalIgnoreCase);
    private sealed class TokenFileModel {
        public string Token { get; set; } = string.Empty;
        public DateTimeOffset ExpiresAt { get; set; }
        public string? BaseUrl { get; set; }
        public string? CustomerUri { get; set; }

        /// <summary>A token that does not say where it came from is not sent anywhere; signing in again replaces it.</summary>
        public bool BelongsTo(string baseUrl, string customerUri) =>
            BaseUrl is not null
            && CustomerUri is not null
            && string.Equals(BaseUrl.TrimEnd('/'), baseUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
            && string.Equals(CustomerUri, customerUri, StringComparison.OrdinalIgnoreCase);
    }
    private sealed class FileModel {
        /// <summary>Gets or sets the base URL.</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Gets or sets the username.</summary>
        public string Username { get; set; } = string.Empty;

        /// <summary>Gets or sets the password.</summary>
        public string Password { get; set; } = string.Empty;

        /// <summary>Gets or sets the bearer token.</summary>
        public string? Token { get; set; }

        /// <summary>Gets or sets the customer URI.</summary>
        public string CustomerUri { get; set; } = string.Empty;

        /// <summary>Gets or sets the API version string.</summary>
        public string ApiVersion { get; set; } = "V25_6";
    }

    private static string GetTokenPath(string? path) {
        if (!string.IsNullOrEmpty(path)) {
            return path!;
        }

        var env = Environment.GetEnvironmentVariable("SECTIGO_TOKEN_CACHE_PATH");
        if (!string.IsNullOrEmpty(env)) {
            return env;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".sectigo", "token.json");
    }

    /// <summary>
    /// Reads a cached token from the default token cache path or a custom path.
    /// Returns <c>null</c> when no cache file exists.
    /// </summary>
    /// <param name="path">Optional custom token cache path; defaults to <c>~/.sectigo/token.json</c> or the <c>SECTIGO_TOKEN_CACHE_PATH</c> environment variable.</param>
    public static TokenInfo? ReadToken(string? path = null) {
        var model = ReadTokenFile(path);
        return model is null ? null : new TokenInfo(model.Token, model.ExpiresAt);
    }

    /// <summary>Reads a cached token that is still valid and was issued for this server and customer.</summary>
    private static TokenInfo? ReadUsableToken(string? path, string baseUrl, string customerUri) {
        var model = ReadTokenFile(path);
        return model is null
            || string.IsNullOrEmpty(model.Token)
            || model.ExpiresAt <= DateTimeOffset.UtcNow
            || !model.BelongsTo(baseUrl, customerUri)
                ? null
                : new TokenInfo(model.Token, model.ExpiresAt);
    }

    private static TokenFileModel? ReadTokenFile(string? path) {
        var tokenPath = Path.GetFullPath(GetTokenPath(path));
        lock (s_tokenPathLocks.GetOrAdd(tokenPath, static _ => new object())) {
            if (!File.Exists(tokenPath)) {
                return null;
            }

            using var stream = new FileStream(tokenPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            try {
                return JsonSerializer.Deserialize<TokenFileModel>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            } catch (JsonException) {
                // A damaged cache is the same as no cache: signing in again replaces it.
                return null;
            }
        }
    }

    /// <summary>
    /// Writes a token to the default token cache path or to the specified path, for use with <see cref="ReadToken"/>.
    /// <c>Load</c> uses only tokens stored together with their server and customer.
    /// </summary>
    /// <param name="info">Token information to persist.</param>
    /// <param name="path">Optional custom token cache path; defaults to <c>~/.sectigo/token.json</c> or the <c>SECTIGO_TOKEN_CACHE_PATH</c> environment variable.</param>
    public static void WriteToken(TokenInfo info, string? path = null) => WriteToken(info, path, baseUrl: null, customerUri: null);

    /// <summary>
    /// Writes a token together with the server and customer it was issued for, so that <c>Load</c> can use it again.
    /// </summary>
    /// <param name="info">Token information to persist.</param>
    /// <param name="path">Custom token cache path, or <c>null</c> for the default path.</param>
    /// <param name="baseUrl">Base URL of the server that issued the token.</param>
    /// <param name="customerUri">Customer URI the token belongs to.</param>
    public static void WriteToken(TokenInfo info, string? path, string? baseUrl, string? customerUri) {
        if (info is null) {
            throw new ArgumentNullException(nameof(info));
        }

        var tokenPath = Path.GetFullPath(GetTokenPath(path));
        var dir = Path.GetDirectoryName(tokenPath);
        if (!string.IsNullOrEmpty(dir)) {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(new TokenFileModel {
            Token = info.Token,
            ExpiresAt = info.ExpiresAt,
            BaseUrl = baseUrl,
            CustomerUri = customerUri
        });
        lock (s_tokenPathLocks.GetOrAdd(tokenPath, static _ => new object())) {
            var tempPath = tokenPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                using (var stream = CreatePrivateFile(tempPath)) {
                    using var writer = new StreamWriter(stream);
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush();
                }

                if (File.Exists(tokenPath)) {
                    File.Replace(tempPath, tokenPath, destinationBackupFileName: null);
                } else {
                    File.Move(tempPath, tokenPath);
                }
            } finally {
                if (File.Exists(tempPath)) {
                    File.Delete(tempPath);
                }
            }
        }
    }

    /// <summary>Creates a file only its owner can read, from the first byte on.</summary>
    private static FileStream CreatePrivateFile(string path) {
#if NET7_0_OR_GREATER
        if (!OperatingSystem.IsWindows()) {
            return new FileStream(path, new FileStreamOptions {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
        }
#endif
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    /// <summary>
    /// Loads configuration from environment variables or a JSON file.
    /// </summary>
    /// <param name="path">Optional path to the JSON file. If not provided, defaults are used.</param>
    /// <param name="tokenPath">Optional path to the token cache file.</param>
    public static ApiConfig Load(string? path = null, string? tokenPath = null) {
        string? baseUrl = Environment.GetEnvironmentVariable("SECTIGO_BASE_URL");
        string? username = Environment.GetEnvironmentVariable("SECTIGO_USERNAME");
        string? password = Environment.GetEnvironmentVariable("SECTIGO_PASSWORD");
        string? token = Environment.GetEnvironmentVariable("SECTIGO_TOKEN");
        string? customerUri = Environment.GetEnvironmentVariable("SECTIGO_CUSTOMER_URI");
        string? version = Environment.GetEnvironmentVariable("SECTIGO_API_VERSION");

        if (baseUrl is not null && token is not null && customerUri is not null) {
            return new ApiConfig(baseUrl, string.Empty, string.Empty, customerUri, ApiVersionHelper.Parse(version), token: token, tokenCachePath: tokenPath);
        }

        var cached = baseUrl is null || customerUri is null ? null : ReadUsableToken(tokenPath, baseUrl, customerUri);

        if (baseUrl is not null && cached is not null && customerUri is not null) {
            return new ApiConfig(baseUrl, string.Empty, string.Empty, customerUri, ApiVersionHelper.Parse(version), token: cached.Token, tokenExpiresAt: cached.ExpiresAt, tokenCachePath: tokenPath);
        }

        if (baseUrl is not null && username is not null && password is not null && customerUri is not null) {
            return new ApiConfig(baseUrl, username, password, customerUri, ApiVersionHelper.Parse(version), tokenCachePath: tokenPath);
        }

        if (string.IsNullOrEmpty(path)) {
            var envPath = Environment.GetEnvironmentVariable("SECTIGO_CREDENTIALS_PATH");
            if (!string.IsNullOrEmpty(envPath)) {
                path = envPath;
            } else {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                path = Path.Combine(home, ".sectigo", "credentials.json");
            }
        }

        if (!File.Exists(path!)) {
            throw new FileNotFoundException($"Configuration file not found: {path}", path);
        }

        using var stream = File.OpenRead(path!);
        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var model = JsonSerializer.Deserialize<FileModel>(json, options)
                    ?? throw new InvalidOperationException("Invalid configuration file.");

        // The expiry belongs to the cached token, not to one written in the credentials file.
        var cache = model.Token is null ? ReadUsableToken(tokenPath, model.BaseUrl, model.CustomerUri) : null;
        var tokenValue = model.Token ?? cache?.Token;
        DateTimeOffset? expires = cache?.ExpiresAt;

        return new ApiConfig(
            model.BaseUrl,
            model.Username,
            model.Password,
            model.CustomerUri,
            ApiVersionHelper.Parse(model.ApiVersion),
            token: tokenValue,
            tokenExpiresAt: expires,
            tokenCachePath: tokenPath);
    }
}
