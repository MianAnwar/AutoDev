# sandboxd image (spec Sections 3.1, 9.1 and 11.1). Build from the AutoDev folder:
#   docker build -f deploy/sandbox/Dockerfile -t autodev-sandboxd .
# Signed and registry-scanned before its digest is added to AutoDev:Sandbox:ImageAllowlist (Defender does not assess
# Kata pods). The image is also the toolchain agents build and test with: the .NET SDK and Node.js.
# TODO(spec §11.2): pin both base images by digest.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props global.json nuget.config ./
COPY src/protos src/protos
COPY src/AutoDev.Contracts src/AutoDev.Contracts
COPY src/AutoDev.Observability src/AutoDev.Observability
COPY src/AutoDev.Sandbox.Daemon src/AutoDev.Sandbox.Daemon
RUN dotnet publish src/AutoDev.Sandbox.Daemon/AutoDev.Sandbox.Daemon.csproj -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS runtime
# git (pinned by the base image's distribution), ripgrep, and the coreutils used by run_command and bundle streaming (dd).
RUN apt-get update \
 && apt-get install -y --no-install-recommends git ripgrep coreutils ca-certificates xz-utils \
 && rm -rf /var/lib/apt/lists/*

# Node.js LTS from the official tarball, checked against the published SHA-256 list.
# VERIFY(spec §11.2): pin NODE_VERSION and its SHA-256 in the build instead of trusting the downloaded list.
ARG NODE_VERSION=22.21.1
RUN curl -fsSLO "https://nodejs.org/dist/v${NODE_VERSION}/node-v${NODE_VERSION}-linux-x64.tar.xz" \
 && curl -fsSL "https://nodejs.org/dist/v${NODE_VERSION}/SHASUMS256.txt" | grep " node-v${NODE_VERSION}-linux-x64.tar.xz\$" | sha256sum -c - \
 && tar -xJf "node-v${NODE_VERSION}-linux-x64.tar.xz" -C /usr/local --strip-components=1 --no-same-owner \
 && rm "node-v${NODE_VERSION}-linux-x64.tar.xz"
# TODO(spec §11.1): further toolchains (Python, Java) when repos that need them are onboarded.

# Non-root user, no setuid or setgid binaries, writable paths only where the pod mounts volumes.
RUN groupadd --gid 10001 sandbox \
 && useradd --uid 10001 --gid 10001 --home-dir /nonexistent --no-create-home --shell /usr/sbin/nologin sandbox \
 && find / -xdev -perm /6000 -type f -exec chmod a-s {} + \
 && mkdir -p /workspace /sandbox/inbox /sandbox/nuget \
 && chown 10001:10001 /workspace /sandbox/inbox /sandbox/nuget

COPY --from=build /app /opt/sandboxd
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    ASPNETCORE_URLS=
USER 10001:10001
EXPOSE 8443
ENTRYPOINT ["dotnet", "/opt/sandboxd/AutoDev.Sandbox.Daemon.dll"]
