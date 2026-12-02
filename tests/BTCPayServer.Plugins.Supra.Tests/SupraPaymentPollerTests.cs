using BTCPayServer.Client.Models;
using BTCPayServer.Plugins.Supra.Services;
using BTCPayServer.Services.Invoices;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraPaymentPollerTests
{
    [Theory]
    [InlineData(InvoiceStatus.Settled, true)]
    [InlineData(InvoiceStatus.Expired, true)]
    [InlineData(InvoiceStatus.Invalid, true)]
    [InlineData(InvoiceStatus.Processing, false)]
    [InlineData(InvoiceStatus.New, false)]
    public void RecyclesOnlyEndedInvoices(InvoiceStatus status, bool expected)
        => Assert.Equal(expected, SupraPaymentPoller.CanRecycle(new InvoiceEntity { Status = status }));
}
