using Wolverine;

namespace LDTTeam.Authentication.Messages.User;

/// <summary>
/// Authoritative snapshot of the Patreon-derived reward state for a user.
/// Published on every sync pass (not only on change) so downstream projections can
/// reconcile state that was missed, e.g. during a message broker outage.
/// </summary>
public record MembershipStateSnapshot(
    Guid UserId,
    List<string> Tiers,
    long LifetimeCents
    ) : IMessage;
