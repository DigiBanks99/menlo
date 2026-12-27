# Build stage
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build

WORKDIR /app

# Restore layer: only the files that decide which packages are needed (SDK pin, package versions,
# project files and their lock files), so the restore is cached until a dependency changes.
# Only Menlo.Api and the projects it references are restored; the test projects aren't needed.
COPY global.json Directory.Build.props Directory.Packages.props BannedSymbols.txt ./
COPY src/api/Menlo.Api/Menlo.Api.csproj src/api/Menlo.Api/packages.lock.json src/api/Menlo.Api/
COPY src/lib/Menlo.Lib/Menlo.Lib.csproj src/lib/Menlo.Lib/packages.lock.json src/lib/Menlo.Lib/
COPY src/lib/Menlo.AI/Menlo.AI.csproj src/lib/Menlo.AI/packages.lock.json src/lib/Menlo.AI/
COPY src/lib/Menlo.Application/Menlo.Application.csproj src/lib/Menlo.Application/packages.lock.json src/lib/Menlo.Application/
COPY src/lib/Menlo.ServiceDefaults/Menlo.ServiceDefaults.csproj src/lib/Menlo.ServiceDefaults/packages.lock.json src/lib/Menlo.ServiceDefaults/
COPY src/ui/Menlo.Ui/Menlo.Ui.csproj src/ui/Menlo.Ui/packages.lock.json src/ui/Menlo.Ui/
RUN dotnet restore src/api/Menlo.Api/Menlo.Api.csproj

# Copy the rest of the source (invalidates only the layers below)
COPY src/ ./src/

# Publish stage
# Publishing builds the API and copies the UI library's stylesheets, scripts and fonts into
# wwwroot, so the image needs no separate front-end build.
FROM build AS publish
RUN dotnet publish src/api/Menlo.Api/Menlo.Api.csproj \
    --no-restore \
    --configuration Release \
    --output /app/publish \
    --self-contained false \
    --verbosity normal

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9 AS runtime

# Install curl for health checks
RUN apt-get update && \
    apt-get install -y curl && \
    rm -rf /var/lib/apt/lists/*

# Create app user (use shadow utils commands)
RUN groupadd --system --gid 1001 appgroup && \
    useradd --system --uid 1001 --gid 1001 --create-home appuser

# Set working directory
WORKDIR /app

# Copy published application
COPY --from=publish /app/publish .

# Change ownership to app user
RUN chown -R appuser:appgroup /app

# Switch to app user
USER appuser

# Expose port
EXPOSE 8080

# Configure ASP.NET Core
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

# Health check
HEALTHCHECK --interval=30s --timeout=10s --start-period=5s --retries=3 \
    CMD curl -f http://localhost:8080/health || exit 1

# Start the application
ENTRYPOINT ["dotnet", "Menlo.Api.dll"]
