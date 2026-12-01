# The .NET SDK with what Naqel's builds and tests need besides it, for build/dotnet.sh.
# Skia, which the headless window tests render with, needs fontconfig and a font.
FROM mcr.microsoft.com/dotnet/sdk:10.0

RUN apt-get update \
    && apt-get install -y --no-install-recommends libfontconfig1 fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/*
