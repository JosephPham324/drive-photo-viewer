# ==============================================================================
# Multi-stage Dockerfile for DriveGalleryApi (.NET 8 Minimal API)
# ==============================================================================

# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy csproj and restore dependencies
COPY ["DriveGalleryApi.csproj", "./"]
RUN dotnet restore "DriveGalleryApi.csproj"

# Copy remaining source code and publish
COPY . .
RUN dotnet publish "DriveGalleryApi.csproj" \
    -c Release \
    -o /app/publish \
    --no-restore

# Final runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Install curl for container healthcheck
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

# Run as non-root user for security
USER $APP_UID

COPY --from=build /app/publish .

# Configure port and environment
ENV ASPNETCORE_URLS=http://+:5050
ENV ASPNETCORE_ENVIRONMENT=Development
EXPOSE 5050

ENTRYPOINT ["dotnet", "DriveGalleryApi.dll"]
