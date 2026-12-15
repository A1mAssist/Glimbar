using System;
using System.Threading;
using System.Threading.Tasks;

namespace Glimbar.Core.Deck.Protocol;

public sealed class DeckPassValidator(IDeckPassStore? store, Func<string, CancellationToken, Task<string?>> storeKey, Func<DateTimeOffset> clock)
{
	public static readonly TimeSpan RefreshThreshold = TimeSpan.FromDays(10);

	public async Task<DeckLicenceReport> ValidateAsync(string subject, string? savedPass, CancellationToken cancellationToken = default(CancellationToken))
	{
		var now = clock();
		string? validSavedPass = null;
		if (DeckPassTokenCodec.TryParseToken(savedPass, out var saved) && saved.Key == subject && saved.ExpiresAt > now)
		{
			validSavedPass = savedPass;
			if (saved.ExpiresAt - now > RefreshThreshold)
				return new DeckLicenceReport(DeckLicenceState.Ok, validSavedPass);
		}

		DeckLicenceReport Fallback(DeckLicenceState state) => validSavedPass is null
			? new DeckLicenceReport(state)
			: new DeckLicenceReport(DeckLicenceState.Ok, validSavedPass);

		// An unconfigured installation can only use an unexpired pass bound to this PC.
		if (store is null)
			return Fallback(DeckLicenceState.Offline);

		string? ticket = await store.GetTicket(cancellationToken).ConfigureAwait(false);
		if (ticket is null)
			return Fallback(DeckLicenceState.Offline);

		string? key;
		try
		{
			key = await storeKey(ticket, cancellationToken).ConfigureAwait(false);
		}
		catch (DeckKeyUnavailableException)
		{
			return Fallback(DeckLicenceState.Offline);
		}
		if (string.IsNullOrEmpty(key))
			return Fallback(DeckLicenceState.SignIn);

		var answer = await store.RequestPass(key, subject, cancellationToken).ConfigureAwait(false);
		if (answer is null)
			return Fallback(DeckLicenceState.Offline);
		if (answer.Refused)
			return new DeckLicenceReport(DeckLicenceState.Refused);
		if (DeckPassTokenCodec.TryParseToken(answer.Pass, out var refreshed) && refreshed.Key == subject && refreshed.ExpiresAt > now)
			return new DeckLicenceReport(DeckLicenceState.Ok, answer.Pass);

		return Fallback(DeckLicenceState.Offline);
	}
}
