using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SectigoCertificateManager;
using System.Management.Automation;

namespace SectigoCertificateManager.PowerShell;

/// <summary>Lists certificates using the Enroll/Enterprise endpoint (<c>/api/v1/certificates</c>).</summary>
/// <para>Use this when your tenant exposes the Enroll API shown in the portal (e.g., https://yourtenant.enroll.enterprise.sectigo.com/api/v1/certificates).</para>
/// <example>
///   <summary>List certificates from an Enroll endpoint</summary>
///   <code>$credential = Get-Credential; Get-SectigoEnrollCertificates -BaseUrl 'https://tenant.enroll.enterprise.sectigo.com' -Username $credential.UserName -Password $credential.GetNetworkCredential().Password -CustomerUri 'tenant' -Size 50</code>
///   <para>Prompts for Enroll credentials and returns the first page of certificates for the tenant.</para>
/// </example>
[Cmdlet(VerbsCommon.Get, "SectigoEnrollCertificates")]
[CmdletBinding()]
[OutputType(typeof(JsonElement))]
public sealed class GetSectigoEnrollCertificatesCommand : AsyncPSCmdlet {
    /// <summary>Base URL, e.g., https://company.enroll.enterprise.sectigo.com.</summary>
    [Parameter(Mandatory = true)]
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>User name for authentication.</summary>
    [Parameter(Mandatory = true)]
    public string Username { get; set; } = string.Empty;

    /// <summary>Password for authentication.</summary>
    [Parameter(Mandatory = true)]
    public string Password { get; set; } = string.Empty;

    /// <summary>Customer URI.</summary>
    [Parameter(Mandatory = true)]
    public string CustomerUri { get; set; } = string.Empty;

    /// <summary>Maximum records to fetch.</summary>
    [Parameter]
    [PSDefaultValue(Value = 30)]
    public int Size { get; set; } = 30;

    /// <summary>Paging offset.</summary>
    [Parameter]
    [PSDefaultValue(Value = 0)]
    public int Position { get; set; } = 0;

    /// <summary>Optional cancellation token.</summary>
    [Parameter]
    public CancellationToken CancellationToken { get; set; }

    /// <summary>Calls the Enroll list endpoint and writes JSON results.</summary>
    protected override async Task ProcessRecordAsync() {
        var trimmedBase = BaseUrl.TrimEnd('/');
        if (!Uri.TryCreate(trimmedBase, UriKind.Absolute, out var address)
            || (!string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) && !address.IsLoopback)) {
            ThrowTerminatingError(new ErrorRecord(
                new ArgumentException("The address must use HTTPS because the password is sent with the request.", nameof(BaseUrl)),
                "HttpsRequired",
                ErrorCategory.InvalidArgument,
                BaseUrl));
        }

        // A redirect would repeat the login and password headers to whichever server it names.
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var client = new HttpClient(handler);
        var url = $"{trimmedBase}/api/v1/certificates?size={Size}&position={Position}";
        WriteVerbose(
            $"Requesting Enroll certificates from '{trimmedBase}' with Size={Size}, Position={Position}.");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("login", Username);
        request.Headers.Add("password", Password);
        request.Headers.Add("customerUri", CustomerUri);

        using var response = await client.SendAsync(request, CancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(body);
        WriteObject(doc.RootElement, true);
    }
}
