# Naqel Server: Naqel as a service, with its web UI, REST API and events, for Linux.
#
#   docker build -f deploy/docker/Dockerfile -t naqel .
#   docker run -d -p 8080:8080 -p 6881:6881 -p 6881:6881/udp -v naqel-data:/data -v /srv/downloads:/downloads -e NAQEL_PASSWORD=... naqel
#
# Its data (the database, plugins, keys and access) is in the /data volume. Jobs save only to the storage locations
# set up on the server: /downloads is one from the first start, the default, so mount a folder there; add others as
# locations. The plugins that come with Naqel, HTTP and BitTorrent, are in /app/plugins and install on the first start;
# BitTorrent's peers reach it on 6881, over TCP and UDP (its Port setting).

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
WORKDIR /src

# The projects first, so restoring is cached until one of them changes
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Directory.Build.props src/
COPY src/Libraries/Directory.Build.props src/Libraries/README.md src/Libraries/
COPY src/Plugins/Directory.Build.props src/Plugins/Directory.Build.targets src/Plugins/
COPY src/Libraries/Compat/ src/Libraries/Compat/
COPY src/Libraries/Naqel.Abstractions/*.csproj src/Libraries/Naqel.Abstractions/
COPY src/Libraries/Naqel.Abstractions/build/ src/Libraries/Naqel.Abstractions/build/
COPY src/Libraries/Naqel.Core/*.csproj src/Libraries/Naqel.Core/
COPY src/Libraries/Naqel.Http/*.csproj src/Libraries/Naqel.Http/
COPY src/Libraries/Naqel.WebDav/*.csproj src/Libraries/Naqel.WebDav/
COPY src/Libraries/Naqel.Sftp/*.csproj src/Libraries/Naqel.Sftp/
COPY src/Libraries/Naqel.Smb/*.csproj src/Libraries/Naqel.Smb/
COPY src/App/Naqel.Manager/*.csproj src/App/Naqel.Manager/
COPY src/App/Naqel.Contracts/*.csproj src/App/Naqel.Contracts/
COPY src/App/Naqel.Data/*.csproj src/App/Naqel.Data/
COPY src/App/Naqel.Application/*.csproj src/App/Naqel.Application/
COPY src/Server/Naqel.Server/*.csproj src/Server/Naqel.Server/
COPY src/Plugins/Naqel.Plugin.Http/*.csproj src/Plugins/Naqel.Plugin.Http/
COPY src/Plugins/Naqel.Plugin.BitTorrent/*.csproj src/Plugins/Naqel.Plugin.BitTorrent/
COPY src/Plugins/Naqel.Plugin.WebDav/*.csproj src/Plugins/Naqel.Plugin.WebDav/
COPY src/Plugins/Naqel.Plugin.Sftp/*.csproj src/Plugins/Naqel.Plugin.Sftp/
COPY src/Plugins/Naqel.Plugin.Smb/*.csproj src/Plugins/Naqel.Plugin.Smb/
COPY src/Plugins/Naqel.Plugin.Ntfy/*.csproj src/Plugins/Naqel.Plugin.Ntfy/
COPY src/Plugins/Naqel.Plugin.Gotify/*.csproj src/Plugins/Naqel.Plugin.Gotify/
COPY src/Plugins/Naqel.Plugin.Webhook/*.csproj src/Plugins/Naqel.Plugin.Webhook/
COPY src/Plugins/Naqel.Plugin.YtDlp/*.csproj src/Plugins/Naqel.Plugin.YtDlp/
COPY src/Plugins/Naqel.Plugin.RealDebrid/*.csproj src/Plugins/Naqel.Plugin.RealDebrid/
COPY src/Plugins/Bundled.targets src/Plugins/
RUN case "$TARGETARCH" in arm64) echo linux-arm64 ;; *) echo linux-x64 ;; esac > /rid \
    && dotnet restore src/Server/Naqel.Server/Naqel.Server.csproj -r "$(cat /rid)"

COPY src/ src/
COPY --from=web /src/src/Server/Naqel.Server/wwwroot/ src/Server/Naqel.Server/wwwroot/
# For the image's platform only, so it brings only that platform's native SQLite; publishing packs the plugins that come
# with Naqel into /app/plugins
RUN dotnet publish src/Server/Naqel.Server/Naqel.Server.csproj -c Release -f net10.0 -r "$(cat /rid)" --self-contained false -o /app --no-restore \
    && mkdir /data /downloads

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./

# A named volume takes the folder's owner, so the server, which doesn't run as root, can write to it. Nothing runs
# in this stage, so an image for another platform builds without emulating it.
COPY --from=build --chown=$APP_UID /data /data
COPY --from=build --chown=$APP_UID /downloads /downloads
VOLUME /data

ENV NAQEL_DATA=/data \
    NAQEL_DEFAULTLOCATION=/downloads \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080 6881 6881/udp
USER $APP_UID
ENTRYPOINT ["dotnet", "Naqel.Server.dll"]
