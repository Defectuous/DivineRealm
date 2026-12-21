# Builds the DIVINE REALM game server into a container image.
# Build from the repository root (docker compose does this for you):
#   docker build -f src/DivineRealm.Server/Dockerfile -t divinerealm-server .

# ---- Stage 1: compile with the full .NET SDK ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first, so "restore" (downloading NuGet packages) is cached until they change.
COPY src/DivineRealm.Sim/DivineRealm.Sim.csproj src/DivineRealm.Sim/
COPY src/DivineRealm.Data/DivineRealm.Data.csproj src/DivineRealm.Data/
COPY src/DivineRealm.Server/DivineRealm.Server.csproj src/DivineRealm.Server/
RUN dotnet restore src/DivineRealm.Server/DivineRealm.Server.csproj

COPY src/DivineRealm.Sim/ src/DivineRealm.Sim/
COPY src/DivineRealm.Data/ src/DivineRealm.Data/
COPY src/DivineRealm.Server/ src/DivineRealm.Server/
RUN dotnet publish src/DivineRealm.Server/DivineRealm.Server.csproj -c Release -o /app --no-restore

# ---- Stage 2: run with only the ASP.NET runtime (much smaller, no compiler) ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

# Two ports: 8080 for the home network, 8081 for the public HTTPS proxy (no dev sign-in).
ENV ASPNETCORE_HTTP_PORTS=8080;8081
EXPOSE 8080 8081

# Folder for the sign-in cookie keys, owned by the non-root "app" user, so a Docker
# volume mounted here keeps them across restarts and updates.
RUN mkdir -p /home/app/.aspnet/DataProtection-Keys && chown -R app:app /home/app/.aspnet
USER app
ENTRYPOINT ["dotnet", "DivineRealm.Server.dll"]
