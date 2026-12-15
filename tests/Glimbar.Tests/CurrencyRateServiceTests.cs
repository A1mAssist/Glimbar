using System.Net;
using System.Net.Http;
using Glimbar.Platform.Windows;

namespace Glimbar.Tests;

public sealed class CurrencyRateServiceTests
{
	[Fact]
	public void OrdersDaysAndSkipsMissingRatesWithoutInventingHistory()
	{
		const string json = """
            {"rates":{"2026-01-03":{"EUR":6,"JPY":9},"2026-01-01":{"EUR":4},"2026-01-02":{"JPY":0}}}
            """;
		var snapshot = CurrencyRateService.ParseRates(json, "USD", ["JPY", "EUR", "GBP"]);
		Assert.Equal(new DateOnly(2026, 1, 3), snapshot.Day);
		Assert.Equal(["JPY", "EUR"], snapshot.Lines.Select(line => line.Code));
		Assert.Null(snapshot.Lines[0].ChangePercent);
		Assert.Equal([4d, 6d], snapshot.Lines[1].Week);
		Assert.Equal(50, snapshot.Lines[1].ChangePercent);
		Assert.Equal(1.5, snapshot.GetExchangeRate("EUR", "JPY"));
		Assert.Equal(6, snapshot.GetExchangeRate("USD", "EUR"));
		Assert.Null(snapshot.GetExchangeRate("EUR", "GBP"));
	}

	[Theory]
	[InlineData(HttpStatusCode.OK)]
	[InlineData(HttpStatusCode.BadGateway)]
	public async Task LateResponseCannotReplaceNewCurrencyOrMarkItOffline(HttpStatusCode status)
	{
		var handler = new DelayedHandler();
		using var service = new CurrencyRateService(handler);
		int notifications = 0;
		service.RatesChanged += () => notifications++;
		service.Configure("EUR: USD");
		Task request = service.RefreshAsync();
		service.Configure("GBP: JPY");
		handler.Reply.SetResult(new HttpResponseMessage(status)
		{
			Content = new StringContent("""{"rates":{"2026-01-03":{"USD":3}}}""")
		});
		await request;
		Assert.Equal("GBP", service.Snapshot.Base);
		Assert.Equal("loading", service.Snapshot.Note);
		Assert.Empty(service.Snapshot.Lines);
		Assert.Equal(2, notifications);
	}

	private sealed class DelayedHandler : HttpMessageHandler
	{
		internal readonly TaskCompletionSource<HttpResponseMessage> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Reply.Task.WaitAsync(cancellationToken);
	}
}
