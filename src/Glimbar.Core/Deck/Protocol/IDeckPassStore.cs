using System.Threading;
using System.Threading.Tasks;

namespace Glimbar.Core.Deck.Protocol;

public interface IDeckPassStore
{
	Task<string?> GetTicket(CancellationToken cancellationToken);

	Task<DeckPassAnswer?> RequestPass(string storeKey, string subject, CancellationToken cancellationToken);
}
