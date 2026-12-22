# syntax=docker/dockerfile:1

FROM node:22-bookworm-slim AS client-build
WORKDIR /src/ClientApp

COPY ClientApp/package.json ClientApp/package-lock.json ./
RUN npm ci

COPY ClientApp/ ./
RUN npm run build -- --configuration production

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend-build
WORKDIR /src

COPY WagoCloudDeviceSimulator.csproj ./
RUN dotnet restore WagoCloudDeviceSimulator.csproj

COPY . .
RUN dotnet publish WagoCloudDeviceSimulator.csproj \
    --configuration Release \
    --output /out \
    --no-restore \
    /p:SkipSpaBuild=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0-bookworm-slim AS final
WORKDIR /app

COPY --from=backend-build /out/ ./
COPY --from=client-build /src/ClientApp/dist/browser/ ./wwwroot/

RUN mkdir -p /app/App_Data && chown -R ${APP_UID}:${APP_UID} /app/App_Data

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__Simulator="Data Source=/app/App_Data/simulator.db"

USER ${APP_UID}
EXPOSE 8080
VOLUME ["/app/App_Data"]

ENTRYPOINT ["dotnet", "WagoCloudDeviceSimulator.dll"]
