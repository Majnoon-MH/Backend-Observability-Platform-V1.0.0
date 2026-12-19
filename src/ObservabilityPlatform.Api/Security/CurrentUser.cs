using ObservabilityPlatform.Application.Identity;

namespace ObservabilityPlatform.Api.Security;

/// <summary>
/// The person behind this request (scoped). Set once, when their token is validated (provisioning them on first
/// sight); read by the access policies and the endpoints. Never set for API-key callers.
/// </summary>
public sealed class CurrentUser(SignInHandler signIn)
{
    /// <summary>The signed-in person, or null when the request carries no valid user token.</summary>
    public SignedInUser? User { get; private set; }

    /// <summary>The signed-in person, for endpoints behind a user policy (the policy guarantees one).</summary>
    public SignedInUser Required =>
        User ?? throw new InvalidOperationException("No signed-in user: the endpoint is not protected by a user policy.");

    /// <summary>Signs the person in. False when the token's identity can't be stored (an invalid subject).</summary>
    public async Task<bool> SignInAsync(SignInIdentity identity, CancellationToken cancellationToken)
    {
        var result = await signIn.HandleAsync(identity, cancellationToken);
        if (result.IsFailure)
        {
            return false;
        }

        User = result.Value;
        return true;
    }
}
