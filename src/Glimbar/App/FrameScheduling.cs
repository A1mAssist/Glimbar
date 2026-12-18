using System.Threading;

namespace Glimbar.App;

// Requests may come from service callbacks on other threads. The render loop
// consumes them before drawing so updates during a draw survive for the next pass.
internal sealed class RedrawRequest
{
	private int _pending = 1;

	public void Request() => Volatile.Write(ref _pending, 1);
	public bool Consume() => Interlocked.Exchange(ref _pending, 0) != 0;
}
