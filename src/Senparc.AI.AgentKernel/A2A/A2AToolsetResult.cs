using A2A;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Senparc.AI.Interfaces;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

namespace Senparc.AI.AgentKernel.A2A
{
    /// <summary>
    /// Result of preparing an A2A toolset.
    /// </summary>
    public sealed class A2AToolsetResult : IAsyncDisposable
    {
        public required A2AAgentOption AgentOption { get; init; }

        public required A2AToolBindingMode BindingMode { get; init; }

        public required string ResolvedBaseUrl { get; init; }

        public required Uri BaseUri { get; init; }

        public required AgentCard AgentCard { get; init; }

        public required IReadOnlyList<string> DiscoveredSkillNames { get; init; }

        public required IReadOnlyList<AITool> ChatTools { get; init; }

        public string? CardDiscoveryError { get; init; }

        /// <summary>
        /// Native Microsoft Agent Framework wrapper for the remote A2A agent.
        /// </summary>
        public AIAgent? RuntimeAgent { get; init; }

        /// <summary>
        /// A2A client used to execute tool calls in LocalFunctionProxy mode.
        /// </summary>
        internal IA2AClient? RuntimeA2AClient { get; init; }

        internal HttpClient? RuntimeHttpClient { get; init; }

        internal bool OwnsRuntimeHttpClient { get; init; }

        public ValueTask DisposeAsync()
        {
            if (RuntimeA2AClient is IDisposable disposableClient)
            {
                disposableClient.Dispose();
            }

            if (OwnsRuntimeHttpClient)
            {
                RuntimeHttpClient?.Dispose();
            }
            return ValueTask.CompletedTask;
        }
    }
}
