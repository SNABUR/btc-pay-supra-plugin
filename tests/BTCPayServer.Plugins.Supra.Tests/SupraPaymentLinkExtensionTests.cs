using BTCPayServer.Client.Models;
using BTCPayServer.Data;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Payments;
using BTCPayServer.Plugins.Supra.Services;
using BTCPayServer.Services.Invoices;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraPaymentLinkExtensionTests
{
    [Fact]
    public void LinkIsTheAddress()
    {
        var network = new SupraNetwork();
        var ext = new SupraPaymentLinkExtension(PaymentTypes.CHAIN.GetPaymentMethodId("SUPRA"), network);
        var prompt = new PaymentPrompt { Destination = "0x" + new string('c', 64) };
        Assert.Equal(prompt.Destination, ext.GetPaymentLink(prompt, null));
    }

    [Theory]
    [InlineData(0, SpeedPolicy.MediumSpeed, 1, PaymentStatus.Processing)]
    [InlineData(1, SpeedPolicy.MediumSpeed, 1, PaymentStatus.Settled)]
    [InlineData(1, SpeedPolicy.HighSpeed, 1, PaymentStatus.Settled)]
    [InlineData(0, SpeedPolicy.HighSpeed, 1, PaymentStatus.Processing)]
    public void PolicyHonorsMinConfirmations(int conf, SpeedPolicy speed, int min, PaymentStatus expected)
        => Assert.Equal(expected, SupraConfirmationPolicy.StatusFor(conf, speed, min));
}
