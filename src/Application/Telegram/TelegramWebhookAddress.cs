namespace Application.Telegram;

// Where Telegram sends updates: the API itself, never the website. Taken from the environment of the host,
// so no address is kept in appsettings or in git
public static class TelegramWebhookAddress
{
    public const string Path = "/api/telegram/webhook";

    // A full https address of the webhook, for a custom domain of the API
    public const string UrlVariable = "TELEGRAM_WEBHOOK_URL";

    // Set by Azure App Service for every app: its default host, e.g. app-name.region.azurewebsites.net
    public const string HostVariable = "WEBSITE_HOSTNAME";

    public static string? FromEnvironment() =>
        Resolve(Environment.GetEnvironmentVariable(UrlVariable), Environment.GetEnvironmentVariable(HostVariable));

    // The explicit address wins; without it the host's own name; without both, nothing is registered
    public static string? Resolve(string? url, string? host)
    {
        if (!string.IsNullOrWhiteSpace(url))
            return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
                   && uri.Scheme == Uri.UriSchemeHttps
                   && string.IsNullOrEmpty(uri.UserInfo)
                ? uri.ToString()
                : null;

        host = host?.Trim();
        if (string.IsNullOrEmpty(host)) return null;

        // A bare host name only: a scheme, a path or a port means the variable is not what Azure sets
        return Uri.CheckHostName(host) == UriHostNameType.Dns && !host.Contains("localhost", StringComparison.OrdinalIgnoreCase)
            ? $"https://{host}{Path}"
            : null;
    }
}
