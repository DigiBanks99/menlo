# ADR-011: Embeddings for Purchased Items

## Status

**Accepted** - 2026-12-31

Supersedes the "Embeddings are dropped" part of [ADR-006](adr-006-llamacpp-and-agent-framework.md), which left them out until a feature needs them. The rest of ADR-006 stays: llama.cpp is still the only model runtime.

## Context

A shop prints the same product in many ways, and each new text had to be sorted by a member. A search by spelling finds likely products, but it is not safe to act on alone: it knows nothing about what words mean, so short texts look alike by accident, and `EIERS` doesn't look like `Eggs`.

An embedding model turns a text into a vector, and texts with a similar meaning get vectors that point the same way. That gives a second opinion that doesn't depend on the spelling. It is wrong at times as well, but seldom in the same way.

The decision was worked through under Requirement [#1193](https://github.com/DigiBanks99/menlo/issues/1193) and is delivered by Spec [#1242](https://github.com/DigiBanks99/menlo/issues/1242).

## Decision

- **Menlo matches an item only when both searches put the same product first** and its spelling score is at least 0.5. Anything else is left to a member. A match made this way teaches Menlo no spelling, and a member's answer is never changed.
- **The model is EmbeddingGemma 300M** (`ggml-org/embeddinggemma-300M-GGUF`, `Q8_0`), served by the same `llama-server` as the other model, and called through the same gate.
- **It has its own setting**, `Menlo:AI:EmbeddingModel`. Empty means off, and Menlo then works with the search by spelling alone.
- **Vectors are bytes in an ordinary table**, and are compared in the API's memory.
- **Pages never wait for the model.** The background worker makes the vectors, and a page uses those that are there.

## Options Considered

### 1. The search by spelling alone

- **Pros**: No model
- **Cons**: Not safe enough to match with, so a member sorts every new text
- **Assessment**: It stays as the first of the two opinions

### 2. Ask the chat model which product an item is

- **Pros**: No second model
- **Cons**: Seconds per item on CPU, with the household's whole list of products in each prompt, while receipts wait for the same model
- **Assessment**: Too slow for every item of every receipt

### 3. Embeddings, with pgvector in PostgreSQL

- **Pros**: Searches a large number of vectors with an index
- **Cons**: An extension that the `postgres:17` image doesn't have, so another database image to run and back up
- **Assessment**: A household has some thousands of texts at most, which are compared in memory in milliseconds

### 4. Embeddings, compared in memory (Selected)

- **Pros**: The database image and its backups stay as they are; a small model that knows many languages
- **Cons**: A second model in the server's memory; the API holds the vectors in its memory

## Consequences

- The model server keeps two models loaded for Menlo. With room for only one, they push each other out and reading a receipt gets slower, so production switches it on by hand after checking that (see the [deployment guide](../../deployment/README.md#matching-purchased-items-by-meaning)).
- Another model means other vectors. Menlo remembers which model, limit and version of the rule it matched with, and when one changes it looks again at what is unsorted and at what the searches matched.
- When the model is away, items wait for it and everything else goes on.

## Related Documents

- [ADR-006: llama.cpp and Microsoft Agent Framework](adr-006-llamacpp-and-agent-framework.md)
- [AI services](../reference/ai-services.md)
- [Purchases](../reference/purchases.md)
