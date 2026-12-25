# 1. Frontend build (React 19 + Vite + Tailwind CSS 4)
FROM node:22-alpine AS web-build
WORKDIR /src/src/FinIzv.Web
COPY src/FinIzv.Web/package.json src/FinIzv.Web/package-lock.json* ./
RUN npm ci
COPY src/FinIzv.Web/ ./
RUN npm run build

# 2. Backend build & publish (.NET 8 LTS)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS api-build
WORKDIR /src
COPY FinIzv.sln ./
COPY src/FinIzv.Domain/FinIzv.Domain.csproj src/FinIzv.Domain/
COPY src/FinIzv.Application/FinIzv.Application.csproj src/FinIzv.Application/
COPY src/FinIzv.Infrastructure/FinIzv.Infrastructure.csproj src/FinIzv.Infrastructure/
COPY src/FinIzv.Api/FinIzv.Api.csproj src/FinIzv.Api/
RUN dotnet restore src/FinIzv.Api/FinIzv.Api.csproj

COPY src/ src/
COPY --from=web-build /src/src/FinIzv.Api/wwwroot src/FinIzv.Api/wwwroot
RUN dotnet publish src/FinIzv.Api/FinIzv.Api.csproj -c Release -o /app/publish --no-restore -p:SkipFrontendBuild=true

# 3. Produkcijski runtime (jedan proces: wwwroot + /api/v1 + /mcp)
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl libfontconfig1 && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /home/app/.aspnet/DataProtection-Keys \
    && chown -R $APP_UID:$APP_UID /home/app/.aspnet
COPY --from=api-build /app/publish ./

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080

USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
  CMD curl -fsS http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "FinIzv.Api.dll"]
