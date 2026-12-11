namespace Cdns.Application.Email;

/// <summary>Masks an address for logs: "jane.doe@example.com" becomes "j***@example.com".</summary>
public static class EmailMask
{
    public static string Mask(string? address)
    {
        var value = (address ?? string.Empty).Trim();
        var at = value.LastIndexOf('@');
        if (at <= 0 || at == value.Length - 1)
            return "***";
        return $"{value[0]}***@{value[(at + 1)..]}";
    }

    /// <summary>The first To address masked, plus a count of any other recipients.</summary>
    public static string MaskRecipients(EmailMessage message)
    {
        var all = (message.To ?? []).Concat(message.Cc ?? []).Concat(message.Bcc ?? []).ToList();
        if (all.Count == 0) return "(none)";
        var first = Mask(message.To is { Count: > 0 } to ? to[0] : all[0]);
        return all.Count == 1 ? first : $"{first} (+{all.Count - 1})";
    }
}
