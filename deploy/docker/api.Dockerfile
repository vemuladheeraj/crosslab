# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ControlPlane/ src/ControlPlane/
RUN dotnet restore src/ControlPlane/CrossLab.Api/CrossLab.Api.csproj
RUN dotnet publish src/ControlPlane/CrossLab.Api/CrossLab.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
RUN mkdir -p /var/lib/crosslab-artifacts && chown $APP_UID /var/lib/crosslab-artifacts
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CrossLab.Api.dll"]
