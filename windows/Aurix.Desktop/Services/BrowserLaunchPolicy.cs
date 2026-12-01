using System;
using System.Text.RegularExpressions;

namespace Aurix.Desktop.Services;

/// <summary>
/// Validates browser destinations and builds deterministic search URLs.
/// This policy opens pages only; it does not automate page controls or forms.
/// </summary>
public static class BrowserLaunchPolicy
{
    public const int MaxUrlLength = 2_048;
    public const int MaxSearchQueryLength = 400;

    public static bool TryValidateUrl(string? value, out Uri uri, out string error)
    {
        uri = null!;
        error = string.Empty;

        var candidate = value?.Trim() ?? string.Empty;
        if (candidate.Length == 0 || candidate.Length > MaxUrlLength)
        {
            error = $"Enter a web address between 1 and {MaxUrlLength} characters.";
            return false;
        }

        if (candidate.Any(char.IsControl) || candidate.Any(char.IsWhiteSpace))
        {
            error = "Web addresses cannot contain whitespace or control characters.";
            return false;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) ||
            !parsed.IsWellFormedOriginalString())
        {
            error = "Enter a complete, valid web address including https:// or http://.";
            return false;
        }

        if (parsed.Scheme is not ("http" or "https"))
        {
            error = "AURIX can open only HTTP or HTTPS web addresses.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(parsed.Host) || parsed.UserInfo.Length > 0)
        {
            error = "Web addresses with embedded usernames or passwords are not allowed.";
            return false;
        }

        if ((parsed.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6) &&
            !Uri.IsLoopback(parsed))
        {
            error = "IP-address destinations are not supported. Use a normal website hostname or localhost for a local preview.";
            return false;
        }

        uri = parsed;
        return true;
    }

    public static bool TryBuildSearchUrl(string? query, out Uri uri, out string error)
    {
        uri = null!;
        error = string.Empty;

        var value = Regex.Replace((query ?? string.Empty).Trim(), @"\s+", " ");
        if (value.Length == 0 || value.Length > MaxSearchQueryLength)
        {
            error = $"Search text must contain between 1 and {MaxSearchQueryLength} characters.";
            return false;
        }

        if (value.Any(char.IsControl))
        {
            error = "Search text cannot contain control characters.";
            return false;
        }

        var address = "https://www.google.com/search?q=" + Uri.EscapeDataString(value);
        return TryValidateUrl(address, out uri, out error);
    }

    public static bool IsSupportedBrowser(string? displayName)
        => string.Equals(displayName, "Google Chrome", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(displayName, "Microsoft Edge", StringComparison.OrdinalIgnoreCase);
}
