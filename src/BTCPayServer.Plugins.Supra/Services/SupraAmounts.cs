using System;
using System.Globalization;
using System.Numerics;

namespace BTCPayServer.Plugins.Supra.Services;

public static class SupraAmounts
{
    // SupraNetwork.Divisibility: SUPRA has 8 decimals.
    private const decimal UnitsPerCoin = 100_000_000m;

    /// <summary>
    /// SUPRA amount (already rounded by BTCPay to the prompt divisibility) as the base-unit string
    /// StarKey's sendTransaction expects. Truncates below one base unit, never rounds up.
    /// </summary>
    public static string ToBaseUnits(decimal amount) =>
        ((BigInteger)decimal.Round(amount * UnitsPerCoin, 0, MidpointRounding.ToZero))
        .ToString(CultureInfo.InvariantCulture);
}
