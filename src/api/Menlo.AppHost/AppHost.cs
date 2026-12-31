using Aspire.Hosting.Dotnet;
using Menlo.AppHost;
using Microsoft.Extensions.Hosting;

IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);

IResourceBuilder<PostgresServerResource> postgres = builder
    .AddPostgres("postgres")
    .WithLifetime(ContainerLifetime.Persistent)
    .WithDataVolume("postgres-menlo")
    .WithPgAdmin();

// Opt-in: run the API with a made-up household that has years of history, in a database of its own.
// Enable with `aspire secret set Menlo:DemoHousehold true` or the `Menlo__DemoHousehold` environment variable.
bool demoHousehold = bool.TryParse(builder.Configuration["Menlo:DemoHousehold"], out bool demo) && demo;

IResourceBuilder<PostgresDatabaseResource> db = postgres
    .AddDatabase(demoHousehold ? "menlo-demo" : "menlo");

IResourceBuilder<DotnetProjectResource>? fillDemoHousehold = demoHousehold
    ? builder
        .AddDotnetProject("demo-household", Path.Join(builder.AppHostDirectory, "..", "Menlo.DemoHousehold"))
        .WithReference(db, "menlo")
        .WithEnvironment("DOTNET_ENVIRONMENT", builder.Environment.EnvironmentName)
        .WaitFor(db)
    : null;

// llama.cpp's OpenAI-compatible server in router mode: it serves the models named in llama/models.ini and loads
// one on its first request, downloading it from Hugging Face into the cache volume the first time. It keeps both loaded,
// so comparing texts doesn't push out the model that reads receipts.
// The tag is pinned; it must be new enough for the qwen35 architecture and MTP speculative decoding.
IResourceBuilder<ContainerResource> llama = builder
    .AddContainer("llama", "ggml-org/llama.cpp", "server-b12242")
    .WithImageRegistry("ghcr.io")
    .WithLifetime(ContainerLifetime.Persistent)
    .WithBindMount(Path.Join(builder.AppHostDirectory, "llama"), "/presets", isReadOnly: true)
    .WithVolume("llama-hf-cache", "/root/.cache")
    .WithArgs("--models-preset", "/presets/models.ini", "--models-max", "2")
    .WithHttpEndpoint(name: "http", targetPort: 8080)
    .WithHttpHealthCheck("/health");

// Menlo:AI:Endpoint is the server's base URL including /v1
EndpointReference llamaEndpoint = llama.GetEndpoint("http");
ReferenceExpression aiEndpoint = ReferenceExpression.Create($"{llamaEndpoint}/v1");
const string EmbeddingModel = "embeddinggemma-300m";

// Opt-in: run the API from the production Dockerfile. Slower to iterate on than the project,
// but exercises the real deployment (Production environment, the published image).
// Enable with `aspire secret set Menlo:BundledUi true` or the `Menlo__BundledUi` environment variable.
bool bundledUi = bool.TryParse(builder.Configuration["Menlo:BundledUi"], out bool bundled) && bundled;

#pragma warning disable ASPIREBROWSERLOGS001 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.
if (bundledUi)
{
    string repoRoot = Path.GetFullPath(Path.Join(builder.AppHostDirectory, "..", "..", ".."));

    builder
        .AddDockerfile("api-bundled", repoRoot)
        .WithHttpEndpoint(name: "http", port: 8080, targetPort: 8080)
        .WithHttpHealthCheck("/health")
        // Mirrors deployment/docker-compose.prod.yml, where Postgres does not offer SSL
        .WithEnvironment("ConnectionStrings__menlo", ReferenceExpression.Create($"{db.Resource.ConnectionStringExpression};SSL Mode=Disable"))
        .WaitFor(db)
        .WaitForCompletionOf(fillDemoHousehold)
        .WithEnvironment("Menlo__AI__Endpoint", aiEndpoint)
        .WithEnvironment("Menlo__AI__EmbeddingModel", EmbeddingModel)
        .WaitFor(llama)
        .WithEntraIdCredentials(builder)
        .WithExternalHttpEndpoints();

    builder.Build().Run();
    return;
}

// The API project serves the UI itself, so there is no separate front-end resource
builder
    .AddDotnetProject("api", Path.Join(builder.AppHostDirectory, "..", "Menlo.Api"))
    .WithHttpHealthCheck("health")
    .WithReference(db, "menlo")
    .WaitFor(db)
    .WaitForCompletionOf(fillDemoHousehold)
    .WithEnvironment("Menlo__AI__Endpoint", aiEndpoint)
    .WithEnvironment("Menlo__AI__EmbeddingModel", EmbeddingModel)
    .WaitFor(llama)
    .WithEntraIdCredentials(builder)
    .WithExternalHttpEndpoints()
    .WithBrowserLogs();

#pragma warning restore ASPIREBROWSERLOGS001 // Type is for evaluation purposes only and is subject to change or removal in future updates.

builder.Build().Run();

