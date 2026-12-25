using LDTTeam.Authentication.Models.App.User;
using Wolverine;

namespace LDTTeam.Authentication.Messages.User;

public record ExternalLoginConnectedToUser(
    Guid UserId,
    AccountProvider Provider,
    string ProviderKey,
    /// <summary>How many times this link was republished while the user row was still missing.
    /// 0 on first delivery.</summary>
    int Attempt = 0
    ) : IMessage;