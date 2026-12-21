# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first so this layer is cached until the package list changes.
COPY ChicksNDrip.csproj ./
RUN dotnet restore

COPY . ./
RUN dotnet publish ChicksNDrip.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Time zone data, so "today" on the dashboard follows Philippine time.
RUN apt-get update \
    && apt-get install -y --no-install-recommends tzdata \
    && rm -rf /var/lib/apt/lists/*

ENV ASPNETCORE_URLS=http://+:10000 \
    ASPNETCORE_ENVIRONMENT=Production \
    APP_TIMEZONE=Asia/Manila \
    DOTNET_NOLOGO=1

COPY --from=build /app/publish ./
RUN mkdir -p /app/App_Data /app/wwwroot/uploads/products

EXPOSE 10000
ENTRYPOINT ["dotnet", "ChicksNDrip.dll"]
