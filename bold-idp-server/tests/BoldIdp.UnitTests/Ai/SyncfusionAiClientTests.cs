using System.Net;
using BoldIdp.Application.Ai;
using BoldIdp.Domain.Ai;
using BoldIdp.Infrastructure.Ai;
using Xunit;

namespace BoldIdp.UnitTests.Ai;

public sealed class SyncfusionAiClientTests
{
    private const string Key = "sk-test-key-123456";
    private const string Answer = """{"choices":[{"message":{"role":"assistant","content":"{\"ok\":true}"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":2}}""";

    private static readonly AiJsonRequest Request = AiSettingsService.TestRequest;

    private static AiConnection Azure(string deployment = "dep") =>
        new(AiProvider.AzureOpenAI, "https://contoso.openai.azure.com", deployment, string.Empty, Key);

    private static SyncfusionAiClient Client(ScriptedHandler handler) => new(new HttpClient(handler, disposeHandler: false));

    [Fact]
    public async Task Azure_call_returns_the_JSON_and_the_SDK_token_counts()
    {
        var handler = new ScriptedHandler().Then(HttpStatusCode.OK, Answer);

        var result = await Client(handler).CompleteJsonAsync(Azure(), Request);

        Assert.True(result.Success);
        Assert.Equal("""{"ok":true}""", result.Json);
        Assert.Equal(10, result.InputTokens);
        Assert.Equal(2, result.OutputTokens);
        var (sent, body) = Assert.Single(handler.Sent);
        Assert.Contains("/openai/deployments/dep/", sent.RequestUri!.AbsolutePath);
        Assert.Contains("api-version=2024-10-21", sent.RequestUri.Query);
        Assert.True(sent.Headers.Contains("api-key"));
        Assert.Contains("\"json_schema\"", body);
        Assert.Contains("\"strict\":true", body);
        Assert.Contains("connection_test", body);
    }

    [Fact]
    public async Task A_rejected_key_is_an_auth_failure_without_the_key_in_the_message()
    {
        var handler = new ScriptedHandler().Then(HttpStatusCode.Unauthorized, "{\"error\":{\"message\":\"bad key " + Key + "\"}}");

        var result = await Client(handler).CompleteJsonAsync(Azure(), Request);

        Assert.False(result.Success);
        Assert.Equal(AiFailure.Auth, result.Failure);
        Assert.Equal("Invalid API key.", result.Message);
        Assert.DoesNotContain(Key, result.Message);
    }

    [Fact]
    public async Task A_missing_deployment_is_not_configured_and_makes_no_request()
    {
        var handler = new ScriptedHandler();

        var result = await Client(handler).CompleteJsonAsync(Azure(deployment: " "), Request);

        Assert.Equal(AiFailure.NotConfigured, result.Failure);
        Assert.Equal(AiSettingsMessages.EnterDeployment, result.Message);
        Assert.Empty(handler.Sent);
    }

    [Theory]
    [InlineData(AiProvider.Ollama)]
    [InlineData(AiProvider.FoundryLocal)]
    public async Task A_local_provider_with_a_bad_URL_is_not_configured(AiProvider provider)
    {
        var result = await Client(new ScriptedHandler()).CompleteJsonAsync(new AiConnection(provider, "not a url", string.Empty, "m", string.Empty), Request);

        Assert.Equal(AiFailure.NotConfigured, result.Failure);
        Assert.Equal(AiSettingsMessages.InvalidServerUrl, result.Message);
    }

    [Fact]
    public async Task OpenAI_call_sends_the_model_and_the_bearer_key()
    {
        var handler = new ScriptedHandler().Then(HttpStatusCode.OK, Answer);

        var result = await Client(handler).CompleteJsonAsync(new AiConnection(AiProvider.OpenAI, string.Empty, string.Empty, "gpt-4.1", Key), Request);

        Assert.True(result.Success);
        var (sent, body) = Assert.Single(handler.Sent);
        Assert.Equal("api.openai.com", sent.RequestUri!.Host);
        Assert.Equal("Bearer", sent.Headers.Authorization?.Scheme);
        Assert.Contains("\"gpt-4.1\"", body);
    }
}
