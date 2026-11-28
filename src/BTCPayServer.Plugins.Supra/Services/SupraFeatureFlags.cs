using System;

namespace BTCPayServer.Plugins.Supra.Services;

public static class SupraFeatureFlags
{
    // SUPRA_NATIVE_FUNGIBLE_ASSET = 64, SUPRA_FUNGIBLE_ASSET_MIGRATION = 65, little-endian bit order.
    public static bool SupraMigratedToFungibleAsset(string featuresHex)
    {
        var hex = featuresHex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? featuresHex[2..] : featuresHex;
        var bytes = Convert.FromHexString(hex);
        return bytes.Length > 8 && (bytes[8] & 0b11) != 0;
    }
}
