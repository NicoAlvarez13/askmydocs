namespace AskMyDocs.Core.Ai;

public static class ChatRoles
{
    public const string System = "system";
    public const string User = "user";
    public const string Assistant = "assistant";
}

public sealed record ChatMessage(string Role, string Content);

/// <summary>Turns text into vectors so similar passages can be found by meaning, not only by exact words.</summary>
public interface IEmbeddingClient
{
    /// <summary>Name of the embedding model. Stored with each document, because vectors from different models cannot be compared.</summary>
    string ModelName { get; }

    /// <summary>Returns one vector per input, in the same order.</summary>
    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken cancellationToken);
}

/// <summary>Generates an answer from a conversation.</summary>
public interface IChatClient
{
    string ModelName { get; }

    Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken);
}
