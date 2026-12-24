using SectigoCertificateManager;
using SectigoCertificateManager.Utilities;
using System.Management.Automation;
using System.Threading;
using System.Threading.Tasks;

namespace SectigoCertificateManager.PowerShell;

/// <summary>Downloads and exports a certificate.</summary>
/// <para>Uses the active Sectigo connection, downloads the certificate, and saves it to disk.</para>
/// <para>The file never contains the private key. When Sectigo holds the key, use Get-SectigoCertificateKeystoreLink to download both.</para>
/// <example>
///   <summary>Export a certificate as PEM</summary>
///   <code>Export-SectigoCertificate -CertificateId 12345 -Path '.\certificate.pem' -Format Pem</code>
///   <para>Downloads the certificate and writes it to the requested path in PEM format.</para>
/// </example>
/// <list type="alertSet">
///   <item>
///     <term>Network</term>
///     <description>Requires connectivity to the Sectigo API.</description>
///   </item>
/// </list>
/// <seealso href="https://learn.microsoft.com/powershell/scripting/developer/cmdlet/writing-a-cmdlet"/>
/// <seealso href="https://github.com/EvotecIT/SectigoCertificateManager"/>
[Cmdlet(VerbsData.Export, "SectigoCertificate")]
[CmdletBinding()]
public sealed class ExportSectigoCertificateCommand : AsyncPSCmdlet {
    /// <summary>The API version to use when calling the legacy API.</summary>
    [Parameter]
    [PSDefaultValue(Value = ApiVersion.V25_6)]
    public ApiVersion ApiVersion { get; set; } = ApiVersion.V25_6;

    /// <summary>The certificate identifier.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    public int CertificateId { get; set; }

    /// <summary>Destination file path.</summary>
    [Parameter(Mandatory = true)]
    [AllowEmptyString]
    public string Path { get; set; } = string.Empty;

    /// <summary>Export format.</summary>
    [Parameter]
    [PSDefaultValue(Value = CertificateFileFormat.Pem)]
    public CertificateFileFormat Format { get; set; } = CertificateFileFormat.Pem;

    /// <summary>Password protecting the PFX when <see cref="CertificateFileFormat.Pfx"/> is used.</summary>
    [Parameter]
    public string? PfxPassword { get; set; }

    /// <summary>Optional cancellation token.</summary>
    [Parameter]
    public CancellationToken CancellationToken { get; set; }

    /// <summary>Downloads and exports a certificate.</summary>
    /// <para>Resolves the active connection, downloads the certificate, and saves it to disk.</para>
    protected override async Task ProcessRecordAsync() {
        if (CertificateId <= 0) {
            var ex = new ArgumentOutOfRangeException(nameof(CertificateId));
            var record = new ErrorRecord(ex, "InvalidCertificateId", ErrorCategory.InvalidArgument, CertificateId);
            ThrowTerminatingError(record);
        }

        if (string.IsNullOrEmpty(Path)) {
            var ex = new ArgumentException("Path cannot be null or empty.", nameof(Path));
            var record = new ErrorRecord(ex, "InvalidPath", ErrorCategory.InvalidArgument, Path);
            ThrowTerminatingError(record);
        }

        // Relative paths belong to the current PowerShell location, not to the folder the process started in.
        var destination = SessionState.Path.GetUnresolvedProviderPathFromPSPath(Path, out var provider, out _);
        if (!string.Equals(provider.Name, "FileSystem", StringComparison.OrdinalIgnoreCase)) {
            var ex = new ArgumentException($"'{Path}' is not a file. Choose a path on a disk.", nameof(Path));
            ThrowTerminatingError(new ErrorRecord(ex, "InvalidPath", ErrorCategory.InvalidArgument, Path));
        }

        if (Format == CertificateFileFormat.Pfx) {
            WriteWarning("The PFX will hold the certificate without its private key. When Sectigo holds the key, use Get-SectigoCertificateKeystoreLink to download both.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(CancelToken, CancellationToken);
        var effectiveToken = linked.Token;

        CertificateService? service = null;
        var usingAdmin = false;
        try {
            if (ConnectionHelper.TryGetAdminConfig(SessionState, out var adminConfig) && adminConfig is not null) {
                service = new CertificateService(adminConfig);
                usingAdmin = true;
            } else {
                var config = ConnectionHelper.GetLegacyConfig(SessionState);
                service = new CertificateService(config);
            }

            WriteVerbose(usingAdmin
                ? $"Downloading certificate {CertificateId} using the Admin API and exporting as {Format} to '{destination}'."
                : $"Downloading certificate {CertificateId} using the legacy API and exporting as {Format} to '{destination}'.");

            using var certificate = await service
                .DownloadCertificateAsync(CertificateId, format: null, cancellationToken: effectiveToken)
                .ConfigureAwait(false);

            switch (Format) {
                case CertificateFileFormat.Pem:
                    CertificateExport.SavePem(certificate, destination);
                    break;
                case CertificateFileFormat.Der:
                    CertificateExport.SaveDer(certificate, destination);
                    break;
                case CertificateFileFormat.Pfx:
                    CertificateExport.SavePfx(certificate, destination, PfxPassword);
                    break;
            }
        } finally {
            service?.Dispose();
        }
    }
}

/// <summary>Supported certificate file formats.</summary>
public enum CertificateFileFormat {
    /// <summary>Privacy Enhanced Mail.</summary>
    Pem,

    /// <summary>Distinguished Encoding Rules.</summary>
    Der,

    /// <summary>PFX container.</summary>
    Pfx
}

