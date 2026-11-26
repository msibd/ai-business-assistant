using System.Text.Json;
using Microsoft.Extensions.AI;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Infrastructure.Ai;

namespace MSI.AI.BusinessAssistant.IntegrationTests;

/// <summary>
/// A fake model for tests. The script sees the conversation so far (including tool results) and returns the next
/// model turn: a text reply or tool calls. It runs behind the same function-invoking pipeline as production, so the
/// real tools execute against the real database.
/// </summary>
public sealed class ScriptedChatClient : IChatClient
{
    public Func<IReadOnlyList<ChatMessage>, ChatResponse> Script { get; set; } = _ => Reply("ঠিক আছে।");

    public int Calls { get; private set; }

    public static ChatResponse Reply(string text) =>
        new(new ChatMessage(ChatRole.Assistant, text)) { Usage = new UsageDetails { InputTokenCount = 4000, OutputTokenCount = 300 } };

    public static ChatResponse CallTool(string name, object arguments) =>
        new(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(Guid.NewGuid().ToString("N"), name,
            JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments)))]))
        { Usage = new UsageDetails { InputTokenCount = 4000, OutputTokenCount = 50 } };

    /// <summary>The JSON returned by the most recent tool call, or null.</summary>
    public static JsonElement? LastToolResult(IReadOnlyList<ChatMessage> messages)
    {
        var result = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().LastOrDefault();
        return result?.Result switch
        {
            null => null,
            JsonElement e when e.ValueKind == JsonValueKind.String => JsonDocument.Parse(e.GetString()!).RootElement,
            JsonElement e => e,
            string s => JsonDocument.Parse(s).RootElement,
            var other => JsonSerializer.SerializeToElement(other),
        };
    }

    /// <summary>Number of tool results so far in this turn (which step of the script we are at).</summary>
    public static int ToolResults(IReadOnlyList<ChatMessage> messages) =>
        messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Count();

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(Script([.. messages]));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>Hands the scripted client to the app, wrapped with the production tool-calling pipeline.</summary>
public sealed class ScriptedChatClientFactory(ScriptedChatClient inner) : IAiChatClientFactory
{
    public IChatClient Create(AiModelTier tier) => AnthropicChatClientFactory.WithTools(inner);
}
