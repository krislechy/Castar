using System.Net;
using System.Text;
using Castar.Services.Receipts;

internal static class NalogConcurrency
{
    internal static async Task RunAsync()
    {
        var transport = new DelayedTickets();
        using var provider = new Nalog(() => new NetworkCredential("test", "test"), transport);
        const string first = "t=20261208T1200&s=10.00&fn=1234567890123456&i=1&fp=123456&n=1";
        var firstRequest = FetchAsync(first);
        var secondRequest = FetchAsync(first.Replace("i=1", "i=2"));
        await transport.BothStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (transport.Authentications != 1)
        {
            throw new Exception("Authentication was duplicated.");
        }

        transport.Release.SetResult();
        await Task.WhenAll(firstRequest, secondRequest).WaitAsync(TimeSpan.FromSeconds(5));
        Console.WriteLine("PASS FNS ticket requests run concurrently; shared authentication runs once");

        async Task FetchAsync(string query)
        {
            try
            {
                await provider.GetReceiptAsync(query, default);
            }
            catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                return;
            }

            throw new InvalidOperationException("Expected the test provider to report service unavailable.");
        }
    }

    private sealed class DelayedTickets : HttpMessageHandler
    {
        private int tickets;
        internal int Authentications;
        internal TaskCompletionSource BothStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/auth"))
            {
                Interlocked.Increment(ref Authentications);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"sessionId\":\"test-session\",\"refresh_token\":\"test-refresh\"}",
                        Encoding.UTF8, "application/json")
                };
            }
            if (Interlocked.Increment(ref tickets) == 2)
            {
                BothStarted.TrySetResult();
            }

            await Release.Task.WaitAsync(token);
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }
}
