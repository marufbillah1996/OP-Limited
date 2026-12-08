# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first so this layer is cached until the project file changes.
COPY src/FeeLedger.Api/FeeLedger.Api.csproj src/FeeLedger.Api/
RUN dotnet restore src/FeeLedger.Api/FeeLedger.Api.csproj

COPY src/FeeLedger.Api/ src/FeeLedger.Api/
RUN dotnet publish src/FeeLedger.Api/FeeLedger.Api.csproj -c Release -o /app --no-restore

# ---- run ----
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .

# The aspnet base image already listens on port 8080 (ASPNETCORE_HTTP_PORTS=8080).
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080

# Run as the unprivileged user that ships with the image.
USER $APP_UID
ENTRYPOINT ["dotnet", "FeeLedger.Api.dll"]
