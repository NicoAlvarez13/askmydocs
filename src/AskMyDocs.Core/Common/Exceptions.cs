namespace AskMyDocs.Core.Common;

/// <summary>The request cannot be processed as sent (empty question, unsupported file...). Maps to 400.</summary>
public sealed class ValidationException(string message) : Exception(message);

/// <summary>The resource does not exist. Maps to 404.</summary>
public sealed class NotFoundException(string message) : Exception(message);

/// <summary>The AI server cannot be reached (for example, Ollama is not running). Maps to 503.</summary>
public sealed class AiUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The AI server answered with an error (model not installed, invalid request...). Maps to 502.</summary>
public sealed class AiProviderException(string message, Exception? inner = null) : Exception(message, inner);
