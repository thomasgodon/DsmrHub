# syntax=docker/dockerfile:1

# ---- Build stage ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy solution + project files first for restore-layer caching.
COPY DsmrHub.slnx ./
COPY DsmrHub/DsmrHub.csproj DsmrHub/
COPY DsmrHub.Application/DsmrHub.Application.csproj DsmrHub.Application/
COPY DsmrHub.Domain/DsmrHub.Domain.csproj DsmrHub.Domain/
COPY DsmrHub.Infrastructure/DsmrHub.Infrastructure.csproj DsmrHub.Infrastructure/
COPY DsmrHub.Tests/DsmrHub.Tests.csproj DsmrHub.Tests/
RUN dotnet restore DsmrHub/DsmrHub.csproj

# Copy the rest of the source and publish (framework-dependent).
COPY . .

# The version the hub reports about itself (MQTT discovery: origin "sw"). The release workflow passes
# the version of the tag; a local `docker build` without it is recognisably not a release.
# Not named VERSION: a build argument is an environment variable during RUN, MSBuild reads those as
# properties, and `Version=unstable` (a build of main) is not a version NuGet can restore with.
ARG HUB_VERSION=0.0.0-dev
RUN dotnet publish DsmrHub/DsmrHub.csproj -c Release -o /app/publish -p:InformationalVersion=$HUB_VERSION

# ---- Runtime stage ----
# The aspnet image (not the smaller runtime image) is required: DsmrHub uses Microsoft.NET.Sdk.Web,
# which references the Microsoft.AspNetCore.App shared framework that the bare runtime image lacks.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Run as the non-root user shipped in the base image.
USER $APP_UID

COPY --from=build /app/publish .

# Read-only web dashboard (DashboardOptions.Port; override with -e DashboardOptions__Port=...).
EXPOSE 8080

# Supply real config via environment variables. The P1 meter is read from a serial port, so on Linux
# point ComPort at the passed-through device and run with `--device`, e.g.
#   docker run --device=/dev/ttyUSB0 -e DsmrOptions__ComPort=/dev/ttyUSB0 -p 8080:8080 dsmrhub
# To smoke-test without hardware, run the built-in synthetic simulator:
#   docker run -e DsmrOptions__UseSimulator=true -p 8080:8080 dsmrhub
# Healthy = the hub answers on its dashboard port and its own loops still move; a device or a broker
# that is offline does not count. With the dashboard switched off there is nothing to ask and the
# check always passes. The short start interval lets a reverse proxy that waits for "healthy"
# (Traefik) route to a new container within seconds.
HEALTHCHECK --interval=30s --timeout=10s --retries=3 --start-period=30s --start-interval=2s \
    CMD ["dotnet", "DsmrHub.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "DsmrHub.dll"]
