# Naqel Server: Naqel as a service, with its web UI, REST API and events, for Linux.
#
#   docker build -f deploy/docker/Dockerfile -t naqel .
#   docker run -d -p 8080:8080 -p 6881:6881 -p 6881:6881/udp -v naqel-data:/data -v /srv/files:/files -e NAQEL_PASSWORD=... naqel
#
# Its data (the database, plugins, keys and access) is in the /data volume. Transfers save only to the locations set up
# on the server: /files is one from the first start, the default, so mount a folder there, which the image's user
# (1654) can write to. It comes without plugins: NAQEL_PLUGINS names those to install as it starts, or they're added in the
# web UI. The target "full" has all of Naqel's plugins, from the build context "plugins", a folder with their packages:
#
#   docker build -f deploy/docker/Dockerfile --target full --build-context plugins=artifacts/plugins -t naqel:full .
#
# With BitTorrent's, peers reach it on 6881, over TCP and UDP (its Port setting).

# The web UI, built where the image is built; it's the same files on every platform
FROM --platform=$BUILDPLATFORM node:24-alpine AS web
WORKDIR /src/src/Server/Naqel.Web
COPY src/Server/Naqel.Web/package.json src/Server/Naqel.Web/package-lock.json ./
RUN npm ci
COPY src/Server/Naqel.Web/ ./
RUN npm run build

# The SDK runs on the machine's own platform and builds for the image's: linux/amd64 or linux/arm64
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
# The version's suffix, such as edge.12; empty for a release
ARG VERSION_SUFFIX=dev
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
COPY --from=web /src/src/Server/Naqel.Server/wwwroot/ src/Server/Naqel.Server/wwwroot/
# For the image's platform only, so it brings only that platform's native SQLite. Each platform has a package cache of its
# own: both are built at once, and NuGet's locks don't reach from one into the other
RUN --mount=type=cache,id=naqel-nuget-$TARGETARCH,target=/root/.nuget/packages \
    dotnet publish src/Server/Naqel.Server --configuration Release --framework net10.0 \
        --runtime "linux-$([ "$TARGETARCH" = arm64 ] && echo arm64 || echo x64)" --self-contained false \
        --output /app "-p:VersionSuffix=$VERSION_SUFFIX" \
    && mkdir /data /files

# Nothing runs in this stage, so an image for another platform builds without emulating it
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS app
WORKDIR /app
COPY --from=build /app ./
# A named volume takes the folder's owner, so the server, which doesn't run as root, can write to it
COPY --from=build --chown=$APP_UID /data /data
COPY --from=build --chown=$APP_UID /files /files
VOLUME /data

ENV NAQEL_DATA=/data \
    NAQEL_DEFAULTLOCATION=/files \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080 6881 6881/udp
USER $APP_UID
ENTRYPOINT ["dotnet", "Naqel.Server.dll"]

# With all of Naqel's plugins, which it installs as it starts
FROM app AS full
COPY --from=plugins *.nupkg ./plugins/

# What's built unless a target is named
FROM app
