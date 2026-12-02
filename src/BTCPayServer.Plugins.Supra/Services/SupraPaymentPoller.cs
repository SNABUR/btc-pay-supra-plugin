using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Client.Models;
using BTCPayServer.Data;
using BTCPayServer.Events;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Data;
using BTCPayServer.Plugins.Supra.Payments;
using BTCPayServer.Services.Invoices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace BTCPayServer.Plugins.Supra.Services;

/// <summary>
/// Polls Supra for deposits to addresses of monitored SUPRA invoices and settles their payments.
/// </summary>
public class SupraPaymentPoller(
    PaymentMethodId pmi,
    SupraAsset asset,
    InvoiceRepository invoiceRepository,
    PaymentService paymentService,
    PaymentMethodHandlerDictionary handlers,
    EventAggregator eventAggregator,
    SupraRpcClient rpc,
    IDbContextFactory<SupraDbContext> dbContextFactory,
    ILogger<SupraPaymentPoller> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxInvoiceAge = TimeSpan.FromDays(7);
    private const int DefaultMinConfirmations = 1;
    private const int MaxRecycledPerPass = 25;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // The feature-flag check only concerns the native SUPRA coin (coin -> FA migration).
            if (asset == SupraAsset.Supra && !await ShouldProcessDepositsAsync(stoppingToken))
                return;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // A bad RpcUrl or an unexpected failure here must not stop the host.
            logger.LogError(ex, "Supra: startup feature flag check failed, deposit detection disabled");
            return;
        }

        var delay = Tick;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, stoppingToken);
                await PollAsync(stoppingToken);
                delay = Tick;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (SupraRateLimitedException ex)
            {
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxBackoff.Ticks));
                logger.LogWarning(ex, "Supra: RPC rate limited, next deposit poll in {Delay}", delay);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Supra: deposit poll failed");
            }
        }
    }

    private async Task<bool> ShouldProcessDepositsAsync(CancellationToken ct)
    {
        var flags = await rpc.GetFeatureFlagsAsync(ct);
        if (flags is null)
        {
            // Not silent: without the flags we cannot prove the coin module is still the one emitting deposits.
            logger.LogError("Supra: could not read feature flags at startup, deposit detection continues without the migration check");
            return true;
        }

        bool migrated;
        try
        {
            migrated = SupraFeatureFlags.SupraMigratedToFungibleAsset(flags);
        }
        catch (FormatException ex)
        {
            logger.LogError(ex, "Supra: feature flags are malformed, refusing to process deposits");
            return false;
        }

        if (migrated)
            logger.LogError("Supra: SUPRA migrated to a fungible asset (features 64/65), deposit detection disabled");
        return !migrated;
    }

    /// <summary>One pass: detect new deposits and recompute confirmations of known ones.</summary>
    private async Task PollAsync(CancellationToken ct)
    {
        // Only the SUPRA instance recycles; the SPIKE instance shares the same address table.
        if (asset == SupraAsset.Supra)
            await RecycleAddressesAsync(ct);

        // Watch the address, not the invoice: BTCPay stops monitoring an invoice when it expires,
        // but a late deposit must still be credited for the full window.
        var cutoff = DateTimeOffset.UtcNow - MaxInvoiceAge;
        List<string> allocatedInvoiceIds;
        await using (var db = await dbContextFactory.CreateDbContextAsync(ct))
        {
            allocatedInvoiceIds = await db.Addresses.AsNoTracking()
                .Where(a => a.InvoiceId != null && a.AllocatedAt >= cutoff)
                .Select(a => a.InvoiceId!)
                .Distinct()
                .ToListAsync(ct);
        }
        if (allocatedInvoiceIds.Count == 0)
            return;

        var invoices = new List<InvoiceEntity>();
        foreach (var invoiceId in allocatedInvoiceIds)
        {
            var invoice = await invoiceRepository.GetInvoice(invoiceId);
            if (invoice is null || invoice.Status is InvoiceStatus.Settled)
                continue;
            invoices.Add(invoice);
        }
        if (invoices.Count == 0)
            return;

        var height = await rpc.GetBlockHeightAsync(ct);
        if (height == 0)
        {
            logger.LogWarning("Supra: could not read block height, skipping deposit poll");
            return;
        }

        var handler = handlers[pmi];
        var minConfirmationsByStore = await LoadMinConfirmationsAsync(invoices, ct);
        var paymentsToUpdate = new List<PaymentEntity>();
        var invoiceIdsToNotify = new HashSet<string>(StringComparer.Ordinal);

        foreach (var invoice in invoices)
        {
            try
            {
                var prompt = invoice.GetPaymentPrompt(pmi);
                if (prompt?.Details is null || handler.ParsePaymentPromptDetails(prompt.Details) is not SupraPaymentPromptDetails promptDetails)
                    continue;
                if (promptDetails.StartBlockHeight == 0)
                    logger.LogWarning("Supra: invoice {InvoiceId} has no start height, watching all deposits for {Address}",
                        invoice.Id, promptDetails.Address);

                var minConfirmations = minConfirmationsByStore.GetValueOrDefault(invoice.StoreId, DefaultMinConfirmations);
                var existingPayments = invoice.GetPayments(false).Where(p => p.PaymentMethodId == pmi).ToList();
                var existingKeys = BuildExistingKeys(existingPayments);

                var fetched = await rpc.GetDepositsAsync(promptDetails.Address, asset, ct);
                foreach (var deposit in SupraDepositMatcher.NewDeposits(fetched, promptDetails.StartBlockHeight, existingKeys))
                {
                    var confirmations = Confirmations(height, deposit.BlockHeight);
                    var paymentData = new PaymentData
                    {
                        Id = SupraDepositMatcher.Key(deposit),
                        Amount = deposit.Amount,
                        Currency = prompt.Currency,
                        Status = SupraConfirmationPolicy.StatusFor(confirmations, invoice.SpeedPolicy, minConfirmations),
                        Created = DateTimeOffset.UtcNow,
                        InvoiceDataId = invoice.Id
                    }.Set(invoice, handler, new SupraPaymentData(deposit.TxHash, deposit.BlockHeight, confirmations, minConfirmations));

                    var payment = await paymentService.AddPayment(paymentData, new HashSet<string>(StringComparer.Ordinal) { deposit.TxHash });
                    if (payment is null)
                    {
                        logger.LogWarning("Supra: deposit {PaymentId} for invoice {InvoiceId} could not be added",
                            paymentData.Id, invoice.Id);
                        continue;
                    }
                    logger.LogInformation("Supra: invoice {InvoiceId} received {Amount} {Currency} in {PaymentId}",
                        invoice.Id, payment.Value, payment.Currency, paymentData.Id);
                    if (prompt.Activated)
                        eventAggregator.Publish(new InvoiceEvent(invoice, InvoiceEvent.ReceivedPayment) { Payment = payment });
                    else
                        // An inactive prompt has no watcher to pick the payment up; just refresh the invoice.
                        invoiceIdsToNotify.Add(invoice.Id);
                }

                foreach (var payment in existingPayments)
                {
                    // A settled payment never goes back to processing, whatever the reorg or RPC says.
                    if (payment.Status is PaymentStatus.Settled)
                        continue;
                    if (handler.ParsePaymentDetails(payment.Details) is not SupraPaymentData details)
                        continue;
                    var confirmations = Confirmations(height, details.BlockHeight);
                    var status = SupraConfirmationPolicy.StatusFor(confirmations, invoice.SpeedPolicy, minConfirmations);
                    // Keep confirmation counts current while the payment is still settling; a settled one no longer changes.
                    if (status == payment.Status &&
                        (status != PaymentStatus.Processing || confirmations == details.Confirmations))
                        continue;
                    payment.Status = status;
                    payment.Details = JToken.FromObject(
                        new SupraPaymentData(details.TxHash, details.BlockHeight, confirmations, details.MinConfirmations),
                        handler.Serializer);
                    paymentsToUpdate.Add(payment);
                    invoiceIdsToNotify.Add(invoice.Id);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (SupraRateLimitedException)
            {
                // Let the poll loop apply backoff instead of hammering the RPC for every invoice.
                throw;
            }
            catch (Exception ex)
            {
                // One malformed prompt/payment blob must not kill detection for every invoice.
                logger.LogError(ex, "Supra: could not process invoice {InvoiceId}, skipping it this tick", invoice.Id);
            }
        }

        if (paymentsToUpdate.Count > 0)
            await paymentService.UpdatePayments(paymentsToUpdate);
        foreach (var invoiceId in invoiceIdsToNotify)
            eventAggregator.Publish(new InvoiceNeedUpdateEvent(invoiceId));
    }

    /// <summary>
    /// Hands an address back 7 days after its invoice ended, whether it received a payment or not.
    /// Late payments inside the window still go to the original invoice; after it, the address can
    /// be reused (sweep the funds if you want them apart, like the Tether plugin).
    /// </summary>
    private async Task RecycleAddressesAsync(CancellationToken ct)
    {
        var cutoff = DateTimeOffset.UtcNow - MaxInvoiceAge;
        List<SupraAddress> candidates;
        await using (var db = await dbContextFactory.CreateDbContextAsync(ct))
        {
            candidates = await db.Addresses.AsNoTracking()
                .Where(a => a.InvoiceId != null && a.AllocatedAt < cutoff)
                .OrderBy(a => a.Id)
                .Take(MaxRecycledPerPass)
                .ToListAsync(ct);
        }

        var freed = 0;
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var invoice = await invoiceRepository.GetInvoice(candidate.InvoiceId!);
            // A missing invoice can't be checked, so its address stays used on purpose.
            if (invoice is null || !CanRecycle(invoice))
                continue;

            await using var db = await dbContextFactory.CreateDbContextAsync(ct);
            var row = await db.Addresses.FirstOrDefaultAsync(a => a.Id == candidate.Id, ct);
            if (row is null || row.InvoiceId != candidate.InvoiceId)
                continue;
            row.InvoiceId = null;
            row.StartBlockHeight = null;
            row.AllocatedAt = default;
            await db.SaveChangesAsync(ct);
            freed++;
        }

        if (freed > 0)
            logger.LogInformation("Supra: recycled {Count} address(es) whose invoices ended over 7 days ago", freed);
    }

    /// <summary>Only an invoice that is still open (partial payment) keeps its address.</summary>
    public static bool CanRecycle(InvoiceEntity invoice)
        => invoice.Status is not (InvoiceStatus.New or InvoiceStatus.Processing);

    private static HashSet<string> BuildExistingKeys(IEnumerable<PaymentEntity> payments)
    {
        // Payment.Id is SupraDepositMatcher.Key: ${TxHash}:${EventIndex}.
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var payment in payments)
            keys.Add(payment.Id);
        return keys;
    }

    private async Task<Dictionary<string, int>> LoadMinConfirmationsAsync(
        IEnumerable<InvoiceEntity> invoices, CancellationToken ct)
    {
        var storeIds = invoices.Select(i => i.StoreId).Distinct().ToArray();
        await using var db = await dbContextFactory.CreateDbContextAsync(ct);
        var rows = await db.Settings.AsNoTracking()
            .Where(s => storeIds.Contains(s.StoreId))
            .ToDictionaryAsync(s => s.StoreId, s => s.MinConfirmations, ct);
        foreach (var storeId in storeIds)
            rows.TryAdd(storeId, DefaultMinConfirmations);
        return rows;
    }

    private static int Confirmations(long currentHeight, long depositBlockHeight)
        => (int)Math.Clamp(currentHeight - depositBlockHeight + 1, 1, int.MaxValue);
}
