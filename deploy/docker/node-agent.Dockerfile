# syntax=docker/dockerfile:1
# Linux container build of the node agent. On Windows, run the agent natively instead
# (dotnet run, or install it as a Windows Service) so it can reach Windows browsers and the Android emulator.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ControlPlane/CrossLab.Contracts/ src/ControlPlane/CrossLab.Contracts/
COPY src/NodeAgent/ src/NodeAgent/
RUN dotnet restore src/NodeAgent/CrossLab.NodeAgent/CrossLab.NodeAgent.csproj
RUN dotnet publish src/NodeAgent/CrossLab.NodeAgent/CrossLab.NodeAgent.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV Agent__StateDirectory=/var/lib/crosslab-agent
USER root
RUN mkdir -p /var/lib/crosslab-agent && chown $APP_UID /var/lib/crosslab-agent
USER $APP_UID
ENTRYPOINT ["dotnet", "CrossLab.NodeAgent.dll"]
