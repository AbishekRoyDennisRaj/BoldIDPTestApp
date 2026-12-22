using BoldIdp.Application.Ai;
using BoldIdp.Domain.Ai;
using Syncfusion.AI.Contract;
using Syncfusion.AI.Core;
using Syncfusion.AI.Providers;

namespace BoldIdp.Infrastructure.Ai;

/// <summary>
/// <see cref="IAiClient"/> over the Syncfusion AI SDK. The SDK builds the provider request, asks for strict JSON-schema output,
/// retries and counts tokens; this class only picks the provider, and turns SDK errors into <see cref="AiFailure"/> with short,
/// safe messages. It never logs or returns the request, the response, the document text or the key.
/// </summary>
public sealed class SyncfusionAiClient : IAiClient
{
    public const string AzureApiVersion = "2024-10-21";
    public const int TimeoutMs = 30_000;
    private static readonly ModelRetryOptions Retry = new(MaxAttempts: 3, InitialDelay: 1000, MaxDelay: 8000);

    private readonly HttpClient? _http;

    /// <param name="http">The HTTP client the SDK sends with; null uses the SDK's shared one. Tests pass one with a scripted handler.</param>
    public SyncfusionAiClient(HttpClient? http = null) => _http = http;

    public async Task<AiCompletionResult> CompleteJsonAsync(AiConnection connection, AiJsonRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(request);
        var (provider, error) = CreateProvider(connection);
        if (provider is null)
        {
            return error!;
        }

        var runner = new SfRunner(provider)
        {
            Instructions = request.Instructions,
            OutputSchema = Output.Object(request.JsonSchema, request.SchemaName),
            IsStrictOutput = true,
            Retry = Retry,
            ModelCallTimeoutMs = TimeoutMs,
        };

        try
        {
            var result = await runner.GenerateAsync(request.Input, cancellationToken: cancellationToken);
            var usage = result.Usage;
            return result.Output is { } output
                ? AiCompletionResult.Ok(output.GetRawText(), usage.InputTokens, usage.OutputTokens)
                : AiCompletionResult.Fail(AiFailure.UnsupportedJson, "This model does not support JSON output.", usage.InputTokens, usage.OutputTokens);
        }
        catch (AIException ex)
        {
            return Map(ex);
        }
    }

    private (IAIProvider? Provider, AiCompletionResult? Error) CreateProvider(AiConnection c)
    {
        var key = c.ApiKey.Length > 0 ? c.ApiKey : null;
        var model = c.Model.Trim();
        switch (c.Provider)
        {
            case AiProvider.AzureOpenAI:
                if (c.DeploymentName.Trim().Length == 0)
                    return (null, AiCompletionResult.Fail(AiFailure.NotConfigured, AiSettingsMessages.EnterDeployment));
                return Endpoint(c.BaseUrl) is { } azure
                    ? (new AzureOpenAIProvider
                    {
                        HttpClient = _http,
                        Name = "azure",
                        Endpoint = azure,
                        DeploymentName = c.DeploymentName.Trim(),
                        ApiKey = key,
                        ApiVersion = AzureApiVersion,
                        Temperature = 0,
                    }, null)
                    : (null, InvalidUrl);
            case AiProvider.OpenAI:
                return (new OpenAIProvider { HttpClient = _http, Name = "openai", ModelId = model, ApiKey = key, Temperature = 0 }, null);
            case AiProvider.Gemini:
                return (new GeminiProvider { HttpClient = _http, Name = "gemini", ModelId = model, ApiKey = key }, null);
            case AiProvider.Anthropic:
                return (new AnthropicProvider { HttpClient = _http, Name = "anthropic", ModelId = model, ApiKey = key }, null);
            case AiProvider.Ollama:
                return Endpoint(c.BaseUrl) is { } ollama
                    ? (new OllamaProvider { HttpClient = _http, Name = "ollama", ModelId = model, Endpoint = ollama }, null)
                    : (null, InvalidUrl);
            case AiProvider.FoundryLocal:
                return Endpoint(c.BaseUrl) is { } foundry
                    ? (new FoundryLocalProvider { HttpClient = _http, Name = "foundry-local", ModelId = model, Endpoint = foundry, ApiKey = key }, null)
                    : (null, InvalidUrl);
            default:
                return (null, AiCompletionResult.Fail(AiFailure.NotConfigured, AiSettingsMessages.ChooseProvider));
        }
    }

    private static AiCompletionResult InvalidUrl { get; } = AiCompletionResult.Fail(AiFailure.NotConfigured, AiSettingsMessages.InvalidServerUrl);

    private static Uri? Endpoint(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri : null;

    private static AiCompletionResult Map(AIException ex) => ex.Code switch
    {
        AIErrorCodes.ProviderCredentialsMissing => AiCompletionResult.Fail(AiFailure.Auth, "Invalid API key."),
        AIErrorCodes.ProviderAuthRejected => ex.StatusCode == 403
            ? AiCompletionResult.Fail(AiFailure.Auth, "The API key is not allowed to use this model.")
            : AiCompletionResult.Fail(AiFailure.Auth, "Invalid API key."),
        AIErrorCodes.ProviderRateLimited => AiCompletionResult.Fail(AiFailure.RateLimited, "Too many requests. Try again later."),
        AIErrorCodes.ProviderModelNotFound => AiCompletionResult.Fail(AiFailure.ModelNotFound, "Model not found, or the server URL is wrong."),
        AIErrorCodes.ProviderUnreachable => AiCompletionResult.Fail(AiFailure.Network, "Could not reach the AI service. Check the server URL."),
        AIErrorCodes.ProviderTimeout => AiCompletionResult.Fail(AiFailure.Timeout, "Timed out."),
        AIErrorCodes.ProviderServerError => AiCompletionResult.Fail(AiFailure.ServerError, "The AI service is not available right now."),
        AIErrorCodes.ProviderContentFiltered => AiCompletionResult.Fail(AiFailure.InvalidResponse, "The provider's content filter blocked the answer."),
        AIErrorCodes.ProviderInvalidRequest => AiCompletionResult.Fail(AiFailure.InvalidResponse, "The AI service rejected the request."),
        _ => AiCompletionResult.Fail(AiFailure.InvalidResponse, "The AI service returned an unexpected answer."),
    };
}
