# API image (D-023): multi-stage build, non-root chiseled runtime.
# The build context is the repository root (see /.dockerignore):
#   docker build -f properties/docker/Dockerfile -t observability-platform-api .

ARG DOTNET_VERSION=10.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION}-noble AS build
WORKDIR /repo

# Restore in its own layer so it reruns only when project or build settings change.
COPY global.json Directory.Build.props .editorconfig ./
COPY properties/build/ properties/build/
COPY src/ObservabilityPlatform.Domain/ObservabilityPlatform.Domain.csproj src/ObservabilityPlatform.Domain/
COPY src/ObservabilityPlatform.Contracts/ObservabilityPlatform.Contracts.csproj src/ObservabilityPlatform.Contracts/
COPY src/ObservabilityPlatform.Application/ObservabilityPlatform.Application.csproj src/ObservabilityPlatform.Application/
COPY src/ObservabilityPlatform.Infrastructure/ObservabilityPlatform.Infrastructure.csproj src/ObservabilityPlatform.Infrastructure/
COPY src/ObservabilityPlatform.Api/ObservabilityPlatform.Api.csproj src/ObservabilityPlatform.Api/
RUN dotnet restore src/ObservabilityPlatform.Api/ObservabilityPlatform.Api.csproj

# Same quality gates as on a workstation: warnings are errors, analyzers on.
COPY src/ src/
RUN dotnet publish src/ObservabilityPlatform.Api/ObservabilityPlatform.Api.csproj \
    --configuration Release --no-restore --output /app /p:UseAppHost=false

# Chiseled: no shell, no package manager, invariant globalization, UTC only.
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-noble-chiseled AS runtime
WORKDIR /app
COPY --from=build /app .

# The image's built-in non-root "app" user (UID 1654).
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "ObservabilityPlatform.Api.dll"]
