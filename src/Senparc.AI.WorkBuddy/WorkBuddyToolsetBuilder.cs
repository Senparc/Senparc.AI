using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Senparc.AI.WorkBuddy;

public static class WorkBuddyToolsetBuilder
{
    public const string DefaultSystemPrompt =
        "You can delegate bounded tasks to WorkBuddy. " +
        "Use WorkBuddy only when the request requires its configured workspace or agent capabilities.";

    public static IReadOnlyList<AITool> BuildTools(
        IWorkBuddyClient client,
        bool includeCancellation = false)
    {
        ArgumentNullException.ThrowIfNull(client);

        async Task<string> RunAsync(
            string prompt,
            string? sessionId = null,
            string? workingDirectory = null,
            CancellationToken cancellationToken = default)
        {
            var run = await client.StartRunAsync(
                new WorkBuddyRunRequest
                {
                    Prompt = prompt,
                    SessionId = sessionId,
                    WorkingDirectory = workingDirectory
                },
                cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Serialize(new
            {
                runId = run.Id,
                status = run.Status.ToString(),
                sessionId = run.SessionId
            });
        }

        async Task<string> StatusAsync(
            string runId,
            CancellationToken cancellationToken = default)
        {
            var run = await client.GetRunAsync(runId, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Serialize(run);
        }

        async Task<string> SessionsAsync(
            CancellationToken cancellationToken = default)
        {
            var sessions = await client.ListSessionsAsync(cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Serialize(sessions);
        }

        var tools = new List<AITool>
        {
            AIFunctionFactory.Create(
                (Delegate)RunAsync,
                new AIFunctionFactoryOptions
                {
                    Name = "workbuddy_run",
                    Description = "Start one bounded WorkBuddy task and return its run ID."
                }),
            AIFunctionFactory.Create(
                (Delegate)StatusAsync,
                new AIFunctionFactoryOptions
                {
                    Name = "workbuddy_status",
                    Description = "Read the status and latest output of a WorkBuddy run."
                }),
            AIFunctionFactory.Create(
                (Delegate)SessionsAsync,
                new AIFunctionFactoryOptions
                {
                    Name = "workbuddy_sessions",
                    Description = "List WorkBuddy sessions available to the configured account."
                })
        };

        if (includeCancellation)
        {
            async Task<string> CancelAsync(
                string runId,
                CancellationToken cancellationToken = default)
            {
                var cancelled = await client.CancelRunAsync(runId, cancellationToken).ConfigureAwait(false);
                return JsonSerializer.Serialize(new { runId, cancelled });
            }

            tools.Add(AIFunctionFactory.Create(
                (Delegate)CancelAsync,
                new AIFunctionFactoryOptions
                {
                    Name = "workbuddy_cancel",
                    Description = "Cancel a running WorkBuddy task when the user explicitly asks."
                }));
        }

        return tools;
    }
}
