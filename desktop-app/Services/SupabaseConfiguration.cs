using System.Text;
using System.Text.Json;

namespace BiblioFlow.Desktop.Services;

public sealed class SupabaseConfiguration
{
    public const string UrlEnvironmentVariable = "BIBLIOFLOW_SUPABASE_URL";
    public const string PublicKeyEnvironmentVariable = "BIBLIOFLOW_SUPABASE_PUBLIC_KEY";

    public SupabaseConfiguration(string projectUrl, string publicKey)
    {
        if (!Uri.TryCreate(projectUrl, UriKind.Absolute, out var uri) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            (uri.Scheme != Uri.UriSchemeHttps &&
             !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            throw new SupabaseConfigurationException(
                $"Set {UrlEnvironmentVariable} to a valid HTTPS Supabase project URL. HTTP is allowed for localhost development.");
        }

        if (string.IsNullOrWhiteSpace(publicKey) ||
            publicKey.Any(char.IsWhiteSpace) ||
            publicKey.Any(char.IsControl) ||
            !IsAllowedPublicKey(publicKey.Trim()))
        {
            throw new SupabaseConfigurationException(
                $"{PublicKeyEnvironmentVariable} must contain a Supabase publishable key or legacy anon key. Service-role and secret keys are not permitted.");
        }

        ProjectUrl = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
        PublicKey = publicKey.Trim();
    }

    public Uri ProjectUrl { get; }
    public string PublicKey { get; }

    public static SupabaseConfiguration FromEnvironment()
    {
        var projectUrl = Environment.GetEnvironmentVariable(UrlEnvironmentVariable);
        var publicKey = Environment.GetEnvironmentVariable(PublicKeyEnvironmentVariable);

        if (string.IsNullOrWhiteSpace(projectUrl) || string.IsNullOrWhiteSpace(publicKey))
        {
            throw new SupabaseConfigurationException(
                $"Configure {UrlEnvironmentVariable} and {PublicKeyEnvironmentVariable} before starting BiblioFlow Desktop.");
        }

        return new SupabaseConfiguration(projectUrl, publicKey);
    }

    private static bool IsAllowedPublicKey(string key)
    {
        if (key.StartsWith("sb_secret_", StringComparison.OrdinalIgnoreCase))
            return false;
        const string publishablePrefix = "sb_publishable_";
        if (key.StartsWith(publishablePrefix, StringComparison.OrdinalIgnoreCase))
            return key.Length > publishablePrefix.Length;

        var segments = key.Split('.');
        if (segments.Length != 3)
            return false;

        try
        {
            var payload = segments[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var bytes = Convert.FromBase64String(payload);
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(bytes));
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("role", out var role) &&
                   role.ValueKind == JsonValueKind.String &&
                   string.Equals(role.GetString(), "anon", StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed class SupabaseConfigurationException(string message) : Exception(message);
