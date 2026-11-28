#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Plugins.Supra.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BTCPayServer.Plugins.Supra.Services;

public class EfSupraAddressStore(IDbContextFactory<SupraDbContext> contextFactory) : ISupraAddressStore
{
    public async Task<SupraAddress?> FindByInvoiceAsync(string storeId, string invoiceId, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        return await context.Addresses
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.StoreId == storeId && a.InvoiceId == invoiceId, ct);
    }

    public async Task<SupraAddress?> TryAllocateAsync(string storeId, string invoiceId, long startBlockHeight, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var address = await context.Addresses
            .OrderBy(a => a.Id)
            .FirstOrDefaultAsync(a => a.StoreId == storeId && a.InvoiceId == null, ct);
        if (address is null)
            return null;

        address.InvoiceId = invoiceId;
        address.StartBlockHeight = startBlockHeight;
        address.AllocatedAt = DateTimeOffset.UtcNow;
        try
        {
            await context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return address;
        }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException
                                   or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
        {
            return null;
        }
    }

    public async Task<int> CountFreeAsync(string storeId, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        return await context.Addresses.CountAsync(a => a.StoreId == storeId && a.InvoiceId == null, ct);
    }

    public async Task<(int Imported, int Skipped)> ImportAsync(string storeId, IReadOnlyList<string> addresses, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var existing = await context.Addresses
            .Where(a => a.StoreId == storeId)
            .Select(a => a.Address)
            .ToHashSetAsync(ct);
        var imported = 0;
        var skipped = 0;
        foreach (var raw in addresses)
        {
            var address = raw.Trim().ToLowerInvariant();
            if (!SupraAddressParser.IsValid(address) || !existing.Add(address))
            {
                skipped++;
                continue;
            }

            context.Addresses.Add(new SupraAddress
            {
                StoreId = storeId,
                Address = address,
                AllocatedAt = DateTimeOffset.UtcNow
            });
            imported++;
        }

        await context.SaveChangesAsync(ct);
        return (imported, skipped);
    }
}
