using System.Net;
using System.Text;

namespace Paperdoll.Core.Tests;

/// <summary>Answers web requests from a made-up table, so no test reaches the network.</summary>
public sealed class StubHttp(Func<HttpRequestMessage, HttpResponseMessage?> answer) : HttpMessageHandler
{
    /// <summary>The address of every request made, in order.</summary>
    public List<Uri> Requests { get; } = [];

    /// <summary>Holds every answer until released, so a request can be left under way.</summary>
    public TaskCompletionSource? Hold { get; set; }

    public static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    /// <summary>How many requests were cancelled while held.</summary>
    public int Cancelled => Volatile.Read(ref _cancelled);

    private int _cancelled;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requests)
            Requests.Add(request.RequestUri!);
        try
        {
            if (Hold is { } hold)
                await hold.Task.WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _cancelled);
            throw;
        }
        return answer(request) ?? new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
