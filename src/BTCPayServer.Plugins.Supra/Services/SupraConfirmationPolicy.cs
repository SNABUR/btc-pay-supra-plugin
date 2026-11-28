using System;
using BTCPayServer.Client.Models;
using BTCPayServer.Data;

namespace BTCPayServer.Plugins.Supra.Services;

public static class SupraConfirmationPolicy
{
    public static PaymentStatus StatusFor(int confirmations, SpeedPolicy speedPolicy, int minConfirmations)
        => confirmations >= RequiredConfirmations(speedPolicy, minConfirmations)
            ? PaymentStatus.Settled
            : PaymentStatus.Processing;

    public static int RequiredConfirmations(SpeedPolicy speedPolicy, int minConfirmations)
        => Math.Max(minConfirmations, speedPolicy switch
        {
            SpeedPolicy.HighSpeed => 0,
            SpeedPolicy.MediumSpeed => 1,
            SpeedPolicy.LowMediumSpeed => 2,
            SpeedPolicy.LowSpeed => 6,
            _ => 6
        });
}
