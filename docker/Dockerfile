# syntax=docker/dockerfile:1
# Build from the repository root:   docker build -f docker/Dockerfile -t scoutpages .
# Multi-architecture (amd64 + arm64): docker buildx build --platform linux/amd64,linux/arm64 -f docker/Dockerfile -t scoutpages .
# GitHub Actions builds and publishes this image to GitHub Container Registry (.github/workflows/docker-publish.yml).

# ─── Angular ──────────────────────────────────────────────────────────────────
# The web app is plain files, the same for every architecture: build it once, natively.
FROM --platform=$BUILDPLATFORM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN --mount=type=cache,target=/root/.npm npm ci --no-audit --no-fund
COPY web/ .
RUN npx ng build --configuration production
# The version shown in the footer: when this image was built (UTC, yy.m.d.HHmmss) and the commit it was built from
# (GitHub Actions passes it; "local" otherwise), as 26.12.8.203015_8fe0625. Declared after the build so a new commit
# doesn't throw away the cached Angular build by itself.
ARG BUILD_COMMIT=local
RUN stamp=$(date -u +'%y %m %d %H%M%S' | awk '{ printf "%d.%d.%d.%s", $1, $2, $3, $4 }') \
 && commit=$(echo "$BUILD_COMMIT" | cut -c1-7) \
 && printf '{"version":"%s_%s","builtAt":"%s","commit":"%s"}\n' "$stamp" "$commit" "$(date -u +'%Y-%m-%d %H:%M:%S UTC')" "$BUILD_COMMIT" \
      > dist/web/browser/version.json \
 && cat dist/web/browser/version.json

# ─── .NET API ─────────────────────────────────────────────────────────────────
# Built natively and published for the target architecture (only its native libraries: SkiaSharp, SQLite), which keeps
# the image small and multi-architecture builds fast.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS api
ARG TARGETARCH
WORKDIR /src
COPY src/ ./src/
# sharing=locked: the amd64 and arm64 builds run in parallel and would otherwise corrupt each other's package extraction.
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked \
    arch=$(case "$TARGETARCH" in amd64|"") echo x64 ;; *) echo "$TARGETARCH" ;; esac) \
 && dotnet restore src/ScoutPages.Api/ScoutPages.Api.csproj -a "$arch" \
 && dotnet publish src/ScoutPages.Api/ScoutPages.Api.csproj -c Release -a "$arch" --self-contained false --no-restore \
      -o /app -p:UseAppHost=false

# ─── Runtime ──────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
# curl for the health check (the base image already has ICU and time zone data).
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
COPY --from=api /app ./
COPY --from=web /web/dist/web/browser ./wwwroot

# Mappable locations: /data/db (SQLite), /data/storage (local documents and images), /data/keys (sign-in keys).
# The folders are writable by any user, so the container can run as the host's user (e.g. TrueNAS apps, 568) on new
# volumes (bind mounts keep the host folder's own permissions: make those owned by that user, mode 750). The sticky bit
# (1777, as /tmp) means a file can only be deleted or replaced by the user that made it: another user id can't swap
# the sign-in keys or the database. The app itself must list /data/keys, so the folders stay readable.
RUN mkdir -p /data/db /data/storage /data/keys && chown -R app:app /data && chmod 0755 /data && chmod 1777 /data/db /data/storage /data/keys
VOLUME ["/data/db", "/data/storage", "/data/keys"]

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DATABASE_PROVIDER=sqlite \
    DATABASE_CONNECTION_STRING="Data Source=/data/db/scoutpages.db" \
    STORAGE_PROVIDER=local \
    STORAGE_LOCAL_PATH=/data/storage \
    DATA_PROTECTION_PATH=/data/keys \
    EMAIL_PROVIDER=none

LABEL org.opencontainers.image.title="ScoutPages" \
      org.opencontainers.image.description="Website for a Scout troop or pack, or many units: events, RSVPs, posts, documents, messaging." \
      org.opencontainers.image.licenses="PolyForm-Noncommercial-1.0.0"

USER app
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 CMD curl -fs http://localhost:8080/healthz || exit 1
ENTRYPOINT ["dotnet", "ScoutPages.Api.dll"]
