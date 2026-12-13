# syntax=docker/dockerfile:1
# Runs the real-browser tests inside the Compose network, so no .NET SDK or unsigned local binaries
# are needed on the host.
FROM mcr.microsoft.com/dotnet/sdk:10.0
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
# Used only to verify independently that session containers are removed.
COPY --from=docker:29-cli /usr/local/bin/docker /usr/local/bin/docker
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ControlPlane/CrossLab.Contracts/ src/ControlPlane/CrossLab.Contracts/
COPY tests/Directory.Build.props tests/
COPY tests/CrossLab.E2E.Tests/ tests/CrossLab.E2E.Tests/
RUN dotnet build tests/CrossLab.E2E.Tests
ENTRYPOINT ["dotnet", "test", "tests/CrossLab.E2E.Tests", "--no-build", "--logger", "console;verbosity=normal"]
