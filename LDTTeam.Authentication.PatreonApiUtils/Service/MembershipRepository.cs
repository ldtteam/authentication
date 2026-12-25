using LDTTeam.Authentication.PatreonApiUtils.Data;
using LDTTeam.Authentication.PatreonApiUtils.Model.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LDTTeam.Authentication.PatreonApiUtils.Service;

/// <summary>
/// Repository-style service for working with <see cref="Membership"/> entities in the Patreon service.
/// All methods are asynchronous and use the application's <see cref="DatabaseContext"/> as the backing store.
/// Implementations should use <see cref="Microsoft.Extensions.Caching.Memory.IMemoryCache"/> to reduce database load.
/// </summary>
public interface IMembershipRepository
{
    /// <summary>
    /// Gets a membership by its <see cref="Membership.MembershipId"/>.
    /// </summary>
    Task<Membership?> GetByIdAsync(Guid membershipId, CancellationToken token = default);

    /// <summary>
    /// Creates or updates a membership in the database.
    /// </summary>
    Task<Membership> CreateOrUpdateAsync(Membership membership, CancellationToken token = default);
    
    /// <summary>
    /// Deletes the membership with the specified id if it exists.
    /// </summary>
    Task DeleteAsync(Guid membershipId, CancellationToken token = default);

    /// <summary>
    /// Gets all membership ids in the database.
    /// </summary>
    Task<IEnumerable<Guid>> GetAllMembershipIdsAsync(CancellationToken token = default);
}

public class MembershipRepository : IMembershipRepository
{
    private readonly DatabaseContext _db;
    private readonly IMemoryCache _cache;
    private readonly ILogger<MembershipRepository> _logger;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);

    public MembershipRepository(DatabaseContext db, IMemoryCache cache, ILogger<MembershipRepository> logger)
    {
        _db = db;
        _cache = cache;
        _logger = logger;
    }

    public async Task<Membership?> GetByIdAsync(Guid membershipId, CancellationToken token = default)
    {
        var cacheKey = $"membership:id:{membershipId}";
        if (_cache.TryGetValue<Membership>(cacheKey, out var membership))
            return membership;
        // Untracked: cached instances are handed to callers that mutate them across scopes,
        // so they must never stay tracked by a (disposed) scope context.
        membership = await _db.Memberships
            .AsNoTracking()
            .Include(m => m.Tiers)
            .FirstOrDefaultAsync(m => m.MembershipId == membershipId, token);
        if (membership != null)
            _cache.Set(cacheKey, membership, CacheDuration);
        return membership;
    }

    public async Task<Membership> CreateOrUpdateAsync(Membership membership, CancellationToken token = default)
    {
        // A concurrent membership-removal handler can delete the row between load and
        // SaveChanges, which surfaces as DbUpdateConcurrencyException (UPDATE affected 0 rows).
        // Reset the tracker and re-apply from fresh data instead of letting it escape.
        for (var attempt = 1; ; attempt++)
        {
        var existing = await _db.Memberships
            .FirstOrDefaultAsync(m => m.MembershipId == membership.MembershipId, token);

        if (existing == null)
        {
            // Add traverses the graph and fixups the tier FKs from the root key.
            _db.Memberships.Add(membership);
            await _db.SaveChangesAsync(token);
            // Update cache
            _cache.Set($"membership:id:{membership.MembershipId}", membership, CacheDuration);
            return membership;
        }

        existing.LifetimeCents = membership.LifetimeCents;
        existing.IsGifted = membership.IsGifted;
        existing.LastChargeDate = membership.LastChargeDate;
        existing.LastChargeSuccessful = membership.LastChargeSuccessful;

        // TierMembership rows have a composite key and no updatable columns, so re-attaching
        // the (untracked, default-keyed) tier instances would re-INSERT rows that already
        // exist and violate PK_TierMemberships. Reconcile by set difference instead:
        // unchanged tiers stay untouched, removed ones are deleted, added ones inserted.
        var desiredTiers = membership.Tiers.Select(t => t.Tier).ToList();
        var storedTiers = await _db.TierMemberships
            .Where(tm => tm.MembershipId == membership.MembershipId)
            .Select(tm => tm.Tier)
            .ToListAsync(token);

        var removedTiers = storedTiers.Except(desiredTiers).ToList();
        if (removedTiers.Count > 0)
        {
            await _db.TierMemberships
                .Where(tm => tm.MembershipId == membership.MembershipId && removedTiers.Contains(tm.Tier))
                .ExecuteDeleteAsync(token);
        }

        foreach (var tier in desiredTiers.Except(storedTiers))
        {
            _db.TierMemberships.Add(new TierMembership
            {
                MembershipId = membership.MembershipId,
                Tier = tier
            });
        }

        try
        {
            await _db.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException) when (attempt < 3)
        {
            _logger.LogWarning(
                "Concurrency conflict while updating membership {MembershipId} (attempt {Attempt}), retrying with fresh data",
                membership.MembershipId, attempt);
            _db.ChangeTracker.Clear();
            continue;
        }

        // Update cache
        _cache.Set($"membership:id:{membership.MembershipId}", existing, CacheDuration);
        return existing;
        }
    }

    public async Task DeleteAsync(Guid membershipId, CancellationToken token = default)
    {
        var membership = await _db.Memberships.FirstOrDefaultAsync(m => m.MembershipId == membershipId, token);
        if (membership != null)
        {
            _db.TierMemberships.RemoveRange(
                await _db.TierMemberships.Where(tm => tm.MembershipId == membershipId).ToListAsync(token)
                );
            _db.Memberships.Remove(membership);
            await _db.SaveChangesAsync(token);
            _cache.Remove($"membership:id:{membershipId}");
        }
    }

    public async Task<IEnumerable<Guid>> GetAllMembershipIdsAsync(CancellationToken token = default)
    {
        return await _db.Memberships.Select(m => m.MembershipId).ToListAsync(token);
    }
}
