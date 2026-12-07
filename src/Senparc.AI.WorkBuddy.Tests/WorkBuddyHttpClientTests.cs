using System.Net;
using System.Text;
using Senparc.AI.WorkBuddy;

namespace Senparc.AI.WorkBuddy.Tests;

[TestClass]
public class WorkBuddyHttpClientTests
{
    [TestMethod]
    public async Task StartRunAsync_MapsSnakeCaseRunResponse()
    {
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.AreEqual(HttpMethod.Post, request.Method);
            Assert.AreEqual("/api/v1/runs", request.RequestUri?.AbsolutePath);
            return Task.FromResult(JsonResponse(
                """{"run_id":"run-1","status":"queued","session_id":"session-1"}"""));
        });

        using var client = new WorkBuddyHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:8080") });

        var result = await client.StartRunAsync(new WorkBuddyRunRequest { Prompt = "hello" });

        Assert.AreEqual("run-1", result.Id);
        Assert.AreEqual(WorkBuddyRunStatus.Queued, result.Status);
        Assert.AreEqual("session-1", result.SessionId);
    }

    [TestMethod]
    public async Task StreamRunAsync_ParsesSseDataAndTerminalEvent()
    {
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.AreEqual("/api/v1/runs/run-1/stream", request.RequestUri?.AbsolutePath);
            var body = """
                       event: delta
                       id: 1
                       data: {"text":"hello","status":"running"}

                       event: done
                       data: [DONE]

                       """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/event-stream")
            });
        });

        using var client = new WorkBuddyHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:8080") });

        var events = new List<WorkBuddyRunEvent>();
        await foreach (var item in client.StreamRunAsync("run-1"))
        {
            events.Add(item);
        }

        Assert.AreEqual(2, events.Count);
        Assert.AreEqual("hello", events[0].Text);
        Assert.AreEqual(WorkBuddyRunStatus.Running, events[0].Status);
        Assert.IsTrue(events[1].IsTerminal);
        Assert.AreEqual(WorkBuddyRunStatus.Completed, events[1].Status);
    }

    [TestMethod]
    public async Task CancelRunAsync_PostsCancelEndpoint()
    {
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.AreEqual(HttpMethod.Post, request.Method);
            Assert.AreEqual("/api/v1/runs/run-1/cancel", request.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        });

        using var client = new WorkBuddyHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:8080") });

        Assert.IsTrue(await client.CancelRunAsync("run-1"));
    }

    private static HttpResponseMessage JsonResponse(string json)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }
}
