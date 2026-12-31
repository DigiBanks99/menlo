# AI Services

`Menlo.AI` gives the API a chat service, a vision service, a decision-model chat client and an embedder, all backed by a local llama.cpp `llama-server` through its OpenAI-compatible API. It uses Microsoft Agent Framework (`Microsoft.Agents.AI`) and `Microsoft.Extensions.AI`. Why llama.cpp and Agent Framework, and not Ollama and Semantic Kernel, is in [ADR-006](../decisions/adr-006-llamacpp-and-agent-framework.md), and why there are embeddings is in [ADR-011](../decisions/adr-011-embeddings-for-purchased-items.md).

The receipt reading worker (see [Receipts API](receipts-api.md#the-reading-worker)) calls the vision service through `IReceiptReader`, and the statement suggestion worker (see [Statements](statements.md#suggested-lines)) calls the chat model through `IMerchantMapper`. The run of [Insights](../explanations/budget-domain.md#stories-written-by-the-model) calls it through `IStoryWriter`. The item matching worker (see [Purchases](purchases.md#matching-by-the-searches)) calls the embedding model through `IEmbedder`. The `/api/ai/health` endpoint calls the chat service.

## How a call flows

```mermaid
flowchart LR
  Endpoint["API endpoint<br/>(/api/ai/health)"] --> Chat[IChatService]
  Worker["Receipt reading worker"] --> Reader[IReceiptReader] --> Vision[IVisionService]
  Matching["Item matching worker"] --> Embedder[IEmbedder] --> Gate
  Chat --> Gate{{IModelGate}}
  Vision --> Gate
  Gate --> ChatAgent["AIAgent<br/>(chat client)"]
  Gate --> VisionAgent["keyed AIAgent<br/>(vision client)"]
  Gate --> Generator["IEmbeddingGenerator"] --> Llama
  ChatAgent --> Llama["llama-server<br/>/v1 (router mode)"]
  VisionAgent --> Llama
  Llama --> Model["qwen3.5-4b<br/>+ image projector"]
  Llama --> Embedding["embeddinggemma-300m"]
```

## Registration

`Program.cs` calls `builder.AddMenloAi()` (`Menlo.AI.Extensions`). It registers:

| Service                                      | Lifetime  | What it is                                                                                     |
| -------------------------------------------- | --------- | ---------------------------------------------------------------------------------------------- |
| `IChatClient`                                | Singleton | OpenAI chat client for `ChatModel`                                                             |
| `AIAgent`                                    | Singleton | Agent over that chat client                                                                    |
| `IChatClient` keyed `Menlo.AI.Decision`      | Singleton | Chat client for `DecisionModel`, or `ChatModel` when it is blank                               |
| `AIAgent` keyed `Menlo.AI.Vision`            | Singleton | Agent over a separate client for `VisionModel`, with a longer network timeout and no retries   |
| `IChatService` → `ChatService`               | Scoped    | Text prompts                                                                                   |
| `IVisionService` → `VisionService`           | Scoped    | Image prompts                                                                                  |
| `IModelGate` → `ModelGate`                   | Singleton | The gate every model call goes through                                                         |
| `IModelProbe` → `ModelProbe`                 | Singleton | Asks llama-server for `/models` with the key and a 3 s patience; logs why when it is offline   |
| `IReceiptReader` → `ReceiptReader`           | Scoped    | Reads a slip's photos into a `ReceiptReading`                                                  |
| `IMerchantMapper` → `MerchantMapper`         | Scoped    | Suggests a budget line for each merchant on a bank statement                                   |
| `IStoryWriter` → `StoryWriter`               | Scoped    | Writes the stories of Insights                                                                 |
| `IChatClient` keyed `Menlo.AI.Story`         | Singleton | Chat client for `ChatModel` that writes stories, with a longer network timeout and no retries  |
| `IEmbedder` → `Embedder`                     | Singleton | Turns texts into vectors                                                                       |
| `IEmbeddingGenerator<string, Embedding<float>>` | Singleton | OpenAI embedding client for `EmbeddingModel`, with a longer network timeout and no retries |
| `AnalysisAgent`                              | Scoped    | The budget agent's full-year analysis: an agent over the chat client with three tools          |
| `ProposalAgent`                              | Scoped    | The budget agent's candidates: an agent over the chat client with the proposal tools           |

The decision client (`AiClientKeys.Decision`) is for decisions such as whether a suggestion is added or dismissed; set `DecisionModel` to move them to a stronger model without moving chat. Callers build their own agents and options over it, so the client itself asks the model not to think unless `EnableThinking` is on, on top of the caller's options. A caller's `RawRepresentationFactory` must return `ChatCompletionOptions` or null; any other type throws `InvalidOperationException`.

The OpenAI client uses its own HTTP transport, not `IHttpClientFactory`, so the service defaults' resilience handler doesn't apply to model calls. If a `System.ClientModel.Primitives.PipelineTransport` is registered, every client uses it; the tests register a stub server this way.

Startup only validates configuration. It doesn't contact the model server, so the API starts and serves budgets while `llama-server` is down.

## Configuration

Settings bind from `Menlo:AI` (`AiSettings`) and are validated on start.

| Key                       | Default      | Rule                                                                                                    |
| ------------------------- | ------------ | ------------------------------------------------------------------------------------------------------- |
| `Menlo:AI:Endpoint`       | none         | Required. Absolute `http` or `https` URL, including `/v1`                                               |
| `Menlo:AI:ChatModel`      | `qwen3.5-4b` | Required. A model name the server serves (a section of its preset file)                                 |
| `Menlo:AI:DecisionModel`  | `ChatModel`  | Optional. The model for decisions. When blank, decisions use `ChatModel`                                |
| `Menlo:AI:VisionModel`    | `qwen3.5-4b` | Required. Separate from `ChatModel` so vision can move to another model; the model needs its projector |
| `Menlo:AI:EmbeddingModel` | none         | Optional. The model that turns texts into vectors. When blank, items aren't matched by meaning          |
| `Menlo:AI:ApiKey`         | none         | The server's `--api-key`. When blank, the client sends `no-key`, which llama.cpp ignores unless it has a key |
| `Menlo:AI:EnableThinking` | `false`      | When false, each request sends `chat_template_kwargs.enable_thinking = false`                           |
| `Menlo:AI:VisionTimeout`  | 10 minutes   | Positive, at most one day. Matches `llama-server`'s 600 s `--timeout` on the production VM                 |
| `Menlo:AI:MappingTimeout` | 3 minutes    | Positive, at most one day. How long one call that maps receipt items or merchants onto budget lines may take once it is through the gate |
| `Menlo:AI:StoryTimeout`   | 3 minutes    | Positive, at most one day. How long one call that writes a story of Insights may take once it is through the gate |
| `Menlo:AI:AnalysisTimeout` | 10 minutes  | Positive, at most one day. How long the analysis agent's whole run may take once it is through the gate |
| `Menlo:AI:AnalysisMaxIterations` | 12    | From 1 to 100. How many times the analysis agent may go back to the model after tool calls in one run   |
| `Menlo:AI:ProposalTimeout` | 10 minutes  | Positive, at most one day. How long the proposal agent's whole run may take once it is through the gate |
| `Menlo:AI:ProposalMaxIterations` | 20    | From 1 to 100. How many times the proposal agent may go back to the model after tool calls in one run   |

## The model gate

`llama-server` answers one request at a time, so every model call in Menlo goes through one in-process gate, `IModelGate`. Without it a call's timeout would run while it waited behind another call.

- `ChatService` and `VisionService` enter the gate themselves. A streaming chat call holds it until the caller has read the last update, or stopped reading.
- Code that calls a model another way, such as the keyed decision client, calls `EnterAsync` first and disposes the lease when its call is done. The gate isn't re-entrant.
- The vision timeout (`VisionTimeout`) starts once a call is through the gate, not while it waits.
- A caller that gives up while waiting gets an `OperationCanceledException` and the gate stays free.

## `IChatService`

- `GetResponseAsync(prompt, cancellationToken)` returns the whole answer, or an empty string.
- `GetStreamingResponseAsync(prompt, cancellationToken)` yields the answer's text as it arrives.

Chat calls use the OpenAI client's defaults: a 100 s network timeout and its retry policy.

## `IVisionService`

- `AnalyzeImageAsync(imageData, mediaType, prompt, cancellationToken)` asks the vision model about an image.
- `ExtractTextAsync(imageData, mediaType, cancellationToken)` transcribes hand-written text with a fixed prompt. It keeps line breaks and writes `[illegible]` for words the model can't read.

Both send the prompt and the image as one user message. They throw:

- `ArgumentException` when the image is empty, the media type isn't `image/jpeg`, `image/png` or `image/webp` (case-insensitive), or, for `AnalyzeImageAsync`, the prompt is blank,
- `TimeoutException` when the call runs past `VisionTimeout`. A cancellation from the caller stays an `OperationCanceledException`.

`AnalyzeImagesAsync(images, mediaType, prompt, responseFormat, started, cancellationToken)` sends several images in one message, optionally with a structured-output format. `started` is called once the call is through the gate, just before it is sent.

A photo can take minutes on CPU, so run vision calls as background work, not inside a request. The vision client's network timeout is `VisionTimeout` plus one minute, so `VisionService`'s own timeout always fires first, and it never retries a call that already ran to the timeout.

`Menlo.AI` doesn't log prompts, images or answers.

## The receipt reader

`IReceiptReader.ReadAsync(photos, started, cancellationToken)` reads 1 to 3 JPEG photos as the pages of one slip, in one vision call. The prompt and the JSON schema are in `ReceiptReader` so they are easy to tune.

- The reply is JSON in a schema where every field is required but may be null: `total`, `date`, `merchant`, `isRefund`, `lines` (each a `description`, an `amount` and a `discount`, any may be null), `discounts` (each a `text` and an `amount`), `unreadLines` and `sawMoreThanOneTotal`. There are no confidence scores.
- Amounts are plain numbers in rand and become ZAR `Money`. A date that isn't `yyyy-MM-dd`, or a field of the wrong type, is left empty without failing the rest.
- A line's `amount` is its full price. A discount printed under an item is that line's `discount`, and `discounts` holds the ones on the whole receipt. Discounts are kept as positive amounts, also when the model answers them below zero, and one of 0 or without an amount is left out.
- When the full prices alone equal the total, and with the discounts they don't, the discounts were already in the prices and are dropped (`ReceiptReading.WithoutDiscountsAlreadyInThePrices`).
- A reply that isn't JSON, or holds nothing, reads as an empty `ReceiptReading`; the receipt then couldn't be read.
- A timeout throws `TimeoutException`; any other exception means the model couldn't be reached or answered. Nothing is logged.

## The merchant mapper

`IMerchantMapper.MapAsync(merchants, lines, cancellationToken)` suggests a budget line for each of at most 20 merchants, in one chat call. The prompt and the JSON schema are in `MerchantMapper`.

- The prompt holds the merchants' descriptions and the lines' names with their category paths, and nothing else about the household. Lines have short keys (`L1`), and the schema allows only the keys offered or `unsorted`.
- `unsorted`, a merchant the reply leaves out, a key that wasn't offered and a reply that isn't JSON all come back as no line.
- It fails as the receipt reader does: `TimeoutException` after `MappingTimeout`, and any other exception when the model couldn't be reached. Nothing is logged.

## The story writer

`IStoryWriter` writes the stories of Insights, one text call each. `StoryWriter` holds both prompts and both JSON schemas.

- `WriteAsync(facts, refused, cancellationToken)` writes one story from its facts: a title, a sentence, what it means, possible causes and what to consider. After a refusal it gets its first text back with the reason.
- `NoticeAsync(facts, year, cancellationToken)` looks for at most two things that only show when the year's facts are put together. Facts have short keys (`F1`), and the schema allows only the keys offered.
- Both get finished facts as sentences and no tools, never think, and stop after 1000 tokens. A reply that isn't the JSON asked for comes back as nothing.
- It fails as the receipt reader does: `TimeoutException` after `StoryTimeout`, and any other exception when the model couldn't be reached. Nothing is logged.
- `Author` is the model and `PromptVersion`. Raise `PromptVersion` with any change to the prompts, the schemas or `StoryCheck`, so that every text is written again.

What it writes isn't checked here: see [Stories written by the model](../explanations/budget-domain.md#stories-written-by-the-model).

## The embedder

`IEmbedder.EmbedAsync(texts, cancellationToken)` turns at most 32 texts into a `TextVector` each, in one call and in the order they were given. `Model` is `EmbeddingModel`, or `null` when it is blank, and then nothing may be asked.

- A vector has length 1, so `TextVector.SimilarityTo` is one multiplication and addition per number.
- The texts are sent as they are. What purchased items look like to the model is in `EmbeddedText` (see [Purchases](purchases.md#matching-by-the-searches)).
- It fails as the receipt reader does: `TimeoutException` after 3 minutes through the gate, and any other exception when the model couldn't be reached. Nothing is logged.

## `/api/ai/health`

`GET /api/ai/health` sends a fixed prompt through `IChatService`. Like every `/api` route it needs a signed-in user.

- `200` with `{ "status": "Healthy", "response": "<the model's answer>" }` when the model answers.
- `500` problem details with `AI service unavailable: <exception message>` when the call fails. The message is there so a wrong API key shows up as `HTTP 401 ... Invalid API Key` (see `deployment/README.md`).

The API's own `/health` doesn't check the model server, so the API stays healthy when AI is down.

## The model server

### Development

The Aspire AppHost runs the `llama` container from `ghcr.io/ggml-org/llama.cpp`, tag `server-b12242` (pinned; it must be new enough for the `qwen35` architecture and MTP speculative decoding). It:

- runs in router mode with `--models-preset /presets/models.ini --models-max 2`, bind-mounting `src/api/Menlo.AppHost/llama/` read-only at `/presets`,
- loads a model on its first request, downloading it from Hugging Face into the persistent `llama-hf-cache` volume the first time, and keeps both loaded,
- is a persistent container with a `/health` check, and the API waits for it,
- runs on CPU only.

The AppHost passes `Menlo__AI__Endpoint` as the container's `http` endpoint plus `/v1` and `Menlo__AI__EmbeddingModel` as `embeddinggemma-300m` to the API, and to `api-bundled` when `Menlo:BundledUi` is on. It sets no API key.

`llama/models.ini` has two presets. `[qwen3.5-4b]` is `unsloth/Qwen3.5-4B-MTP-GGUF:UD-Q4_K_XL`, Jinja chat templates, a 16384-token context, one parallel slot, the image projector (`mmproj-auto`) and MTP draft decoding. It mirrors the production VM's preset. `[embeddinggemma-300m]` is `ggml-org/embeddinggemma-300M-GGUF:Q8_0`, with a 2048-token context.

### Production

Production starts no model server. The API container uses host networking and calls the VM's shared `llama-server` at `http://127.0.0.1:9931/v1`. CD sets the endpoint and model names at the top of `.github/workflows/cd.yml` (`MENLO_AI_ENDPOINT`, `MENLO_AI_CHAT_MODEL`, `MENLO_AI_VISION_MODEL`) and the key from the `MENLO_AI_API_KEY` secret, and fails early when the secret is missing. The embedding model is the `MENLO_AI_EMBEDDING_MODEL` repository variable, and unset leaves it off. Setup and troubleshooting are in `deployment/README.md`.

## Tests

- `Menlo.AI.Tests` tests `ChatService`, `VisionService`, `ModelGate`, `ModelProbe`, `ReceiptReader` and the mappers over a substitute `IChatClient`, and tests the registration, `StoryWriter`, `Embedder` and the request shape against `StubLlamaServer`, an `HttpMessageHandler` registered through an `HttpClientPipelineTransport`.
- `TestWebApplicationFactory` replaces `IChatService` and `IVisionService` with substitutes unless `UseMockAiServices = false`.
- `AiLiveTests` (`Menlo.Api.Tests`) and `VisionLiveTests` (`Menlo.AI.Tests`) call a real `llama-server`. They're skipped unless `MENLO_AI_LIVE_ENDPOINT` is set to its base URL including `/v1`, for example the Aspire `llama` resource's URL, so CI never needs a model. The vision test can take minutes on CPU.
