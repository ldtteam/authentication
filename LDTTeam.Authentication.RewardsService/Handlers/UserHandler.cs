using LDTTeam.Authentication.Messages.Rewards;
using LDTTeam.Authentication.Messages.User;
using LDTTeam.Authentication.Models.App.User;
using LDTTeam.Authentication.RewardsService.Service;
using Microsoft.Extensions.Logging;

namespace LDTTeam.Authentication.RewardsService.Handlers;

public partial class UserHandler(
    IUserTiersRepository userTiersRepository,
    IUserLifetimeContributionsRepository userLifetimeContributionsRepository,
    IRewardsCalculationService rewardsCalculationService,
    ILogger<UserHandler> logger)
{
    public async Task Handle(UserTiersAdded message)
    {
        var userId = message.UserId;
        var tiers = message.Tiers.ToList();
        LogHandlingUserTiersAddedForUseridUseridWithTiersTiers(logger, message.UserId, string.Join(", ", tiers));
        await userTiersRepository.AddUserTiersAsync(userId, message.Provider, tiers);
        await rewardsCalculationService.RecalculateRewardsAsync(userId);
    }

    public async Task Handle(UserTiersRemoved message)
    {
        var userId = message.UserId;
        var tiers = message.Tiers.ToList();
        LogHandlingUserTiersRemovedForUseridUseridWithTiersTiers(logger, userId, string.Join(", ", tiers));
        await userTiersRepository.RemoveUserTiersAsync(userId, message.Provider, tiers);
        await rewardsCalculationService.RecalculateRewardsAsync(userId);
    }
    
    public async Task Handle(UserLifetimeContributionIncreased message)
    {
        LogHandlingUserLifetimeContributionIncreased(logger, message.UserId, message.AdditionalContributionAmount);
        var current = await userLifetimeContributionsRepository.GetUserLifetimeContributionAsync(message.UserId);
        var updated = current + message.AdditionalContributionAmount;
        await userLifetimeContributionsRepository.SetUserLifetimeContributionAsync(message.UserId, updated);
        await rewardsCalculationService.RecalculateRewardsAsync(message.UserId);
    }

    public async Task Handle(UserLifetimeContributionUpdated message)
    {
        LogHandlingUserLifetimeContributionUpdated(logger, message.UserId, message.NewLifetimeContributionAmount);
        await userLifetimeContributionsRepository.SetUserLifetimeContributionAsync(message.UserId, message.NewLifetimeContributionAmount);
        await rewardsCalculationService.RecalculateRewardsAsync(message.UserId);
    }
    
    public async Task Handle(RecalculateRewardsForUser message)
    {
        LogHandlingRecalculaterewardsforuserForUseridUserid(logger, message.UserId);
        await rewardsCalculationService.RecalculateRewardsAsync(message.UserId);
    }

    /// <summary>
    /// Reconciles the rewards projections to the authoritative Patreon state. Used for users whose
    /// change events were missed (e.g. broker outage), so a sync pass can heal them idempotently.
    /// </summary>
    public async Task Handle(MembershipStateSnapshot message)
    {
        LogHandlingMembershipstatesnapshotForUseridUserid(logger, message.UserId, string.Join(", ", message.Tiers), message.LifetimeCents);
        var current = await userTiersRepository.GetUserTiersAsync(message.UserId, AccountProvider.Patreon);
        var missing = message.Tiers.Except(current).ToList();
        var stale = current.Except(message.Tiers).ToList();
        if (missing.Count > 0)
            await userTiersRepository.AddUserTiersAsync(message.UserId, AccountProvider.Patreon, missing);
        if (stale.Count > 0)
            await userTiersRepository.RemoveUserTiersAsync(message.UserId, AccountProvider.Patreon, stale);
        await userLifetimeContributionsRepository.SetUserLifetimeContributionAsync(message.UserId, message.LifetimeCents);
        await rewardsCalculationService.RecalculateRewardsAsync(message.UserId);
    }

    #region Logging

    [LoggerMessage(LogLevel.Information, "Handling UserTiersAdded for UserId: {userId} with Tiers: {tiers}")]
    static partial void LogHandlingUserTiersAddedForUseridUseridWithTiersTiers(ILogger<UserHandler> logger, Guid userId, string tiers);

    [LoggerMessage(LogLevel.Information, "Handling UserTiersRemoved for UserId: {userId} with Tiers: {tiers}")]
    static partial void LogHandlingUserTiersRemovedForUseridUseridWithTiersTiers(ILogger<UserHandler> logger, Guid userId, string tiers);

    [LoggerMessage(LogLevel.Information, "Handling UserLifetimeContributionIncreased for UserId: {userId} with AdditionalContributionAmount: {amount}")]
    static partial void LogHandlingUserLifetimeContributionIncreased(ILogger<UserHandler> logger, Guid userId, decimal amount);

    [LoggerMessage(LogLevel.Information, "Handling UserLifetimeContributionUpdated for UserId: {userId} with NewLifetimeContributionAmount: {amount}")]
    static partial void LogHandlingUserLifetimeContributionUpdated(ILogger<UserHandler> logger, Guid userId, decimal amount);

    #endregion

    [LoggerMessage(LogLevel.Information, "Handling RecalculateRewardsForUser for UserId: {userId}")]
    static partial void LogHandlingRecalculaterewardsforuserForUseridUserid(ILogger<UserHandler> logger, Guid userId);

    [LoggerMessage(LogLevel.Information, "Reconciling MembershipStateSnapshot for UserId: {userId} with Tiers: {tiers} and LifetimeCents: {lifetime}")]
    static partial void LogHandlingMembershipstatesnapshotForUseridUserid(ILogger<UserHandler> logger, Guid userId, string tiers, long lifetime);
}