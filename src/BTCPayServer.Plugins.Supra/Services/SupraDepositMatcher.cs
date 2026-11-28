using System;
using System.Collections.Generic;
using System.Globalization;

namespace BTCPayServer.Plugins.Supra.Services;

public static class SupraDepositMatcher
{
    /// <summary>
    /// Deposits at or after <paramref name="startBlockHeight"/> that are not already accounted for.
    /// A start height of 0 means the allocation never learned the chain height, so everything counts.
    /// </summary>
    public static IReadOnlyList<SupraDeposit> NewDeposits(
        IEnumerable<SupraDeposit> fetched, long startBlockHeight, IReadOnlySet<string> existingKeys)
    {
        var seen = new HashSet<string>(existingKeys, StringComparer.Ordinal);
        var result = new List<SupraDeposit>();
        foreach (var deposit in fetched)
        {
            if (startBlockHeight != 0 && deposit.BlockHeight < startBlockHeight)
                continue;
            if (seen.Add(Key(deposit.TxHash, deposit.Amount)))
                result.Add(deposit);
        }
        return result;
    }

    // 8 decimals is the chain's divisibility; canonical form keeps keys stable across decimal scales.
    public static string Key(string txHash, decimal amount)
        => $"{txHash}:{amount.ToString("0.########", CultureInfo.InvariantCulture)}";
}
