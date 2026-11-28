using System.Text;
using FluentValidation;
using FluentValidation.Results;

namespace HCM.Infrastructure.Challenge;

/// <summary>
/// Encodes FHIR Bundle "next" links as opaque page tokens and decodes them safely.
///
/// SSRF guard: a decoded token is accepted only if it points at the configured
/// challenge base URL (same host and path prefix). The scheme is forced to https,
/// because the sandbox's HAPI server emits http:// links whose 301 redirect would
/// drop the Authorization header (see docs/challenge-recon.md).
/// </summary>
public static class ChallengePageToken
{
    /// <summary>Encodes an absolute next-link URL as base64url text.</summary>
    public static string Encode(Uri nextLink)
    {
        var bytes = Encoding.UTF8.GetBytes(nextLink.AbsoluteUri);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    /// Decodes a page token and validates it against the base URL.
    /// Input: token from the client, the configured base Uri.
    /// Returns: an https Uri under the base. Throws ValidationException when invalid.
    /// </summary>
    public static Uri Decode(string token, Uri baseUri)
    {
        Uri candidate;
        try
        {
            var padded = token.Replace('-', '+').Replace('_', '/');
            padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            candidate = new Uri(text, UriKind.Absolute);
        }
        catch (Exception exception) when (exception is FormatException or UriFormatException)
        {
            throw Invalid();
        }

        // Host and path must match the configured tenant — anything else is rejected
        var sameHost = string.Equals(candidate.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase);
        var basePath = baseUri.AbsolutePath.TrimEnd('/');
        var underBasePath = candidate.AbsolutePath.TrimEnd('/').StartsWith(basePath, StringComparison.Ordinal);
        var allowedScheme = candidate.Scheme is "http" or "https";
        if (!sameHost || !underBasePath || !allowedScheme || !string.IsNullOrEmpty(candidate.UserInfo))
            throw Invalid();

        // Force https and the base port (upgrade only — never downgrade)
        var secure = new UriBuilder(candidate) { Scheme = Uri.UriSchemeHttps, Port = baseUri.Port };
        return secure.Uri;
    }

    // Builds the 400 error returned for any malformed or foreign token
    private static ValidationException Invalid() =>
        new("Invalid page token.", [new ValidationFailure("pageToken", "The page token is invalid or has expired. Reload the list.")]);
}
