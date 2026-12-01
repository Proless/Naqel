# Naqel Server: Naqel as a service, with its web UI, REST API and events, for Linux.
#
#   docker build -t naqel .
#   docker run -d -p 8080:8080 -v naqel-data:/data -v /srv/downloads:/downloads -e NAQEL_PASSWORD=... naqel
#
# Its data (the database, plugins, keys and access) is in the /data volume. Jobs save only to the storage locations
# set up on the server, so mount the folders it may use, such as /downloads, and add them as locations. The HTTP
# plugin isn't on NuGet yet, so the image brings it in a feed of its own, one of the catalog's sources at first.

# The web UI, built where the image is built; it's the same files on every platform
FROM --platform=$BUILDPLATFORM node:24-alpine AS web
WORKDIR /src/src/Naqel.Web
COPY src/Naqel.Web/package.json src/Naqel.Web/package-lock.json ./
RUN npm ci
COPY src/Naqel.Web/ ./
RUN npm run build

# The SDK runs on the machine's own platform and builds for the image's: linux/amd64 or linux/arm64
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# The projects first, so restoring is cached until one of them changes
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Directory.Build.props src/README.md src/
COPY src/Compat/ src/Compat/
COPY src/Naqel.Core/*.csproj src/Naqel.Core/
COPY src/Naqel.Http/*.csproj src/Naqel.Http/
COPY src/Naqel.Plugins/*.csproj src/Naqel.Plugins/
COPY src/Naqel.Manager/*.csproj src/Naqel.Manager/
COPY src/Naqel.Contracts/*.csproj src/Naqel.Contracts/
COPY src/Naqel.Data/*.csproj src/Naqel.Data/
COPY src/Naqel.Application/*.csproj src/Naqel.Application/
COPY src/Naqel.Server/*.csproj src/Naqel.Server/
COPY plugins/Naqel.Http.Plugin/*.csproj plugins/Naqel.Http.Plugin/
RUN case "$TARGETARCH" in arm64) echo linux-arm64 ;; *) echo linux-x64 ;; esac > /rid \
    && dotnet restore src/Naqel.Server/Naqel.Server.csproj -r "$(cat /rid)" \
    && dotnet restore plugins/Naqel.Http.Plugin/Naqel.Http.Plugin.csproj -p:PackPlugins=true

COPY src/ src/
COPY plugins/Naqel.Http.Plugin/ plugins/Naqel.Http.Plugin/
COPY --from=web /src/src/Naqel.Server/wwwroot/ src/Naqel.Server/wwwroot/
# For the image's platform only, so it brings only that platform's native SQLite
RUN dotnet publish src/Naqel.Server/Naqel.Server.csproj -c Release -f net10.0 -r "$(cat /rid)" --self-contained false -o /app --no-restore \
    && dotnet pack plugins/Naqel.Http.Plugin/Naqel.Http.Plugin.csproj -c Release -p:PackPlugins=true -o /app/feed --no-restore \
    && mkdir /data

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./

# A named volume takes the folder's owner, so the server, which doesn't run as root, can write to it. Nothing runs
# in this stage, so an image for another platform builds without emulating it.
COPY --from=build --chown=$APP_UID /data /data
VOLUME /data

ENV NAQEL_DATA=/data \
    NAQEL_PLUGINSOURCES__0=/app/feed \
    NAQEL_PLUGINSOURCES__1=https://api.nuget.org/v3/index.json \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Naqel.Server.dll"]
