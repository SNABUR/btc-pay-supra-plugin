#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Abstractions.Constants;
using BTCPayServer.Abstractions.Extensions;
using BTCPayServer.Client;
using BTCPayServer.Data;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Data;
using BTCPayServer.Plugins.Supra.Services;
using BTCPayServer.Plugins.Supra.ViewModels;
using BTCPayServer.Services.Stores;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;

namespace BTCPayServer.Plugins.Supra.Controllers;

[Area("Supra")]
[Route("stores/{storeId}/supra")]
[Authorize(Policy = Policies.CanModifyStoreSettings, AuthenticationSchemes = AuthenticationSchemes.Cookie)]
public class SupraStoreController(
    ISupraAddressStore addressStore,
    IDbContextFactory<SupraDbContext> contextFactory,
    StoreRepository storeRepository,
    SpikeOptions spikeOptions) : Controller
{
    private const string ViewPath = "/Views/Supra/Settings.cshtml";
    private static readonly PaymentMethodId Pmi = PaymentTypes.CHAIN.GetPaymentMethodId("SUPRA");
    private static readonly PaymentMethodId SpikePmi = PaymentTypes.CHAIN.GetPaymentMethodId("SPIKE");

    [HttpGet("")]
    public async Task<IActionResult> Settings(string storeId, CancellationToken cancellationToken)
    {
        var model = new SupraSettingsViewModel();
        var store = await storeRepository.FindStore(storeId);
        model.Enabled = store?.GetPaymentMethodConfig(Pmi, false) is not null;
        model.SpikeEnabled = store?.GetPaymentMethodConfig(SpikePmi, false) is not null;
        model.SpikeMaxInvoiceUsd = spikeOptions.MaxInvoiceUsd;
        await using (var db = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            var settings = await db.Settings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.StoreId == storeId, cancellationToken);
            if (settings is not null)
            {
                model.MinConfirmations = settings.MinConfirmations;
            }
        }

        await FillPoolAsync(storeId, model, cancellationToken);
        return View(ViewPath, model);
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Settings(string storeId, SupraSettingsViewModel model,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? addresses = null;
        if (!string.IsNullOrWhiteSpace(model.Addresses))
        {
            try
            {
                addresses = SupraAddressParser.Parse(model.Addresses);
            }
            catch (FormatException ex)
            {
                ModelState.AddModelError(nameof(model.Addresses), ex.Message);
            }
        }

        if (!ModelState.IsValid)
        {
            await FillPoolAsync(storeId, model, cancellationToken);
            return View(ViewPath, model);
        }

        var (imported, skipped) = addresses is null
            ? (0, 0)
            : await addressStore.ImportAsync(storeId, addresses, cancellationToken);

        await using (var db = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            var settings = await db.Settings.FindAsync(new object[] { storeId }, cancellationToken);
            if (settings is null)
            {
                settings = new SupraStoreSettings { StoreId = storeId };
                db.Settings.Add(settings);
            }

            settings.MinConfirmations = model.MinConfirmations;
            settings.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }

        var store = await storeRepository.FindStore(storeId);
        if (store is not null)
        {
            store.SetPaymentMethodConfig(Pmi, model.Enabled ? new JObject() : null);
            store.SetPaymentMethodConfig(SpikePmi, model.SpikeEnabled ? new JObject() : null);
            await storeRepository.UpdateStore(store);
        }

        var message = "SUPRA settings saved.";
        if (addresses is not null)
            message += $" {imported} address(es) imported, {skipped} duplicate(s) skipped.";
        TempData.SetStatusSuccess(message);

        return RedirectToAction(nameof(Settings), new { storeId });
    }

    private async Task FillPoolAsync(string storeId, SupraSettingsViewModel model,
        CancellationToken cancellationToken)
    {
        model.FreeAddresses = await addressStore.CountFreeAsync(storeId, cancellationToken);

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        model.UsedAddresses = await db.Addresses
            .CountAsync(a => a.StoreId == storeId && a.InvoiceId != null, cancellationToken);
        model.RecentAddresses = await db.Addresses
            .AsNoTracking()
            .Where(a => a.StoreId == storeId && a.InvoiceId != null)
            .OrderByDescending(a => a.AllocatedAt)
            .Take(10)
            .ToListAsync(cancellationToken);
    }
}
