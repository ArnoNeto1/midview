namespace Midview.Agent;

// What a browser wrote into a file's Zone.Identifier stream when it saved it.
public sealed record ZoneMark(int? ZoneId, string? HostUrl, string? ReferrerUrl);

public static class ZoneIdentifier
{
    // Reads the INI text of the stream: the [ZoneTransfer] section, keys in any
    // case, CRLF or LF. Anything missing or unreadable comes back null.
    public static ZoneMark Parse(string streamText)
    {
        int? zoneId = null;
        string? hostUrl = null, referrerUrl = null;
        var inSection = false;

        foreach (var raw in (streamText ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inSection = line.Equals("[ZoneTransfer]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection) continue;

            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();

            if (key.Equals("ZoneId", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(value, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var id))
                    zoneId = id;
            }
            else if (key.Equals("HostUrl", StringComparison.OrdinalIgnoreCase))
                hostUrl = value.Length > 0 ? value : null;
            else if (key.Equals("ReferrerUrl", StringComparison.OrdinalIgnoreCase))
                referrerUrl = value.Length > 0 ? value : null;
        }

        return new ZoneMark(zoneId, hostUrl, referrerUrl);
    }
}
