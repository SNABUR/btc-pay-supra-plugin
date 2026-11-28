using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace BTCPayServer.Plugins.Supra.Services;

public static class SupraAddressParser
{
    private static readonly Regex Pattern = new("^0x[0-9a-f]{64}$", RegexOptions.Compiled);

    public static bool IsValid(string address) => Pattern.IsMatch(address);

    public static IReadOnlyList<string> Parse(string text)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var addresses = new List<string>();
        var invalid = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().ToLowerInvariant();
            if (line.Length == 0)
                continue;
            if (!Pattern.IsMatch(line))
                invalid.Add(line);
            else if (seen.Add(line))
                addresses.Add(line);
        }

        if (invalid.Count > 0)
            throw new FormatException($"Invalid SUPRA address(es): {string.Join(", ", invalid)}");
        return addresses;
    }
}
