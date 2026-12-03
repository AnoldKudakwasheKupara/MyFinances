using MyFinances.Contracts;

namespace MyFinances.Mobile.Core;

/// <summary>
/// Where the server is and the tokens for it. The app keeps them in
/// Android's encrypted storage; the tests keep them in memory.
/// </summary>
public interface ISession
{
	string ServerUrl { get; }

	Task<StoredTokens?> TokensAsync();

	Task StoreAsync(TokenResponse tokens);

	/// <summary>Forget the tokens: the server no longer accepts them.</summary>
	void SignOut();
}

public sealed record StoredTokens(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt)
{
	public bool Expired => DateTimeOffset.UtcNow >= ExpiresAt;

	/// <summary>A minute early, so a token never runs out mid-request.</summary>
	public static StoredTokens From(TokenResponse tokens) => new(
		tokens.AccessToken,
		tokens.RefreshToken,
		DateTimeOffset.UtcNow.AddSeconds(Math.Max(0, tokens.ExpiresIn - 60)));
}
