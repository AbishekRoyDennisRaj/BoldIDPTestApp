# ST-AI-SDK Syncfusion AI SDK Integration

Spec format: leaf-v3
Specification ID: ST-AI-SDK
Domain: ai-sdk-integration
Repository: server
Work item: TBD
Status: IMPLEMENTED

Bold IDP had its own AI provider adapters and AI response parsing. The provider call, strict JSON-schema output, retries, timeout and token counting now use the Syncfusion AI SDK (`Syncfusion.AI.Providers`, `Syncfusion.AI.Core` 36.1.29 from nuget.org).

## Requirements

- **R1** Each replacement is made only when the SDK offers equivalent or better behaviour. Otherwise the existing code stays and the reason is recorded under Evaluation Results.
- **R2** `IAiClient.CompleteJsonAsync`, `AiFailure`, the prompts, grounding and usage counting are unchanged. Document classification, extraction and schema mapping behave as before.
- **R3** The providers offered are the SDK's: Azure OpenAI (the default), OpenAI, Google Gemini (native), Anthropic, Ollama and Foundry Local. The model is free text. OpenRouter, Custom (OpenAI-compatible URL), the live model list and the token-estimate fallback are removed. Bedrock is not offered yet.
- **R4** No keys or endpoints in source; live tests read them from environment variables.
- **Out of scope:** masking (a later task decides whether the SDK's `PresidioAnonymizer` can replace it).

## Acceptance Criteria

- The SDK client and the removed HTTP client give identical JSON and token counts for classification, extraction, schema-mapping and connection-test requests against Azure OpenAI.
- A rejected key maps to `AiFailure.Auth` with "Invalid API key."; an unknown deployment maps to `AiFailure.ModelNotFound`.
- The AI unit tests pass; failures elsewhere are the same as on the commit before this change.

## Evaluation Results

| Area | Decision |
|---|---|
| Azure OpenAI, OpenAI, Gemini, Anthropic, Ollama, Foundry Local calls | Replaced by the SDK provider classes through `SfRunner` (`SyncfusionAiClient`). |
| Structured JSON answer | Replaced by `Output.Object(schemaJson)` with `IsStrictOutput`. |
| Retry and timeout | `ModelRetryOptions` (3 attempts, 1 s to 8 s) and `ModelCallTimeoutMs` = 30000. |
| Token usage | `RunResult.Usage`. No estimate when the provider reports none. |
| Errors | `AiFailure` kept; `AIException.Code` is mapped to it. The Azure-specific "Deployment not found" wording is gone: it now reads "Model not found, or the server URL is wrong." |
| OpenRouter, Custom, model list (`GET /models`) | Removed: the SDK has no equivalent. Settings saved with a removed provider read as never saved. |
| Masking | Kept unchanged. `PresidioAnonymizer` is regex-based and one-way; `AiMasking` masks the values of Sensitive fields and restores them in the answer. To be decided in a later task. |

Live check (Azure OpenAI, `gpt-4.1`): old and new clients returned identical JSON and identical token counts for classification, extraction, schema mapping and the connection test.

## Open Questions

- Masking: can `PresidioAnonymizer` replace `AiMasking`, and should the per-field flag move to a global AI-tab setting?
- Bedrock needs a region and AWS credentials; it was left out because it changes the stored settings shape.

# Implementation Log

| Date | Task | Work item | Type | What changed | Sections updated |
|---|---|---|---|---|---|
| 2026-05 | T-sdk-eval | TBD | api-change | SDK-backed `SyncfusionAiClient`; provider set changed to the SDK's; list-models endpoint, OpenRouter and Custom removed; Admin > AI updated | All |
