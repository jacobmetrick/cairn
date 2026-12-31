# Cairn Server. Build it from the repository's root, as it uses the shared tape reader in src/:
#   docker build -f server/Dockerfile -t cairn-server .
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /cairn
COPY src/Cairn.Tape src/Cairn.Tape
COPY src/Cairn.Client src/Cairn.Client
COPY src/Cairn.Runs src/Cairn.Runs
COPY server/global.json server/Directory.Build.props server/
COPY server/proto server/proto
COPY server/src server/src
WORKDIR /cairn/server
RUN dotnet publish src/Cairn.Server -c Release -a $TARGETARCH --self-contained false -o /out --nologo && mkdir -p /empty/data

# The small image, without a shell or a package manager. It runs as a user without rights.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /out .
COPY LICENSE server/THIRD-PARTY-NOTICES.txt ./
COPY --from=build --chown=1654:1654 /empty/data /data
ENV Cairn__DataFolder=/data ASPNETCORE_HTTP_PORTS=8080 DOTNET_EnableDiagnostics=0
USER 1654
EXPOSE 8080
VOLUME /data
HEALTHCHECK --interval=30s --timeout=10s --start-period=60s CMD ["dotnet", "cairn-server.dll", "healthy"]
ENTRYPOINT ["dotnet", "cairn-server.dll"]
