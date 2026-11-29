# Una sola imagen: .NET sirve la API y la aplicación React en la misma URL.
FROM node:22-slim AS web
WORKDIR /web
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY backend/MyTime.Api/MyTime.Api.csproj backend/MyTime.Api/
RUN dotnet restore backend/MyTime.Api/MyTime.Api.csproj
COPY backend/MyTime.Api/ backend/MyTime.Api/
RUN dotnet publish backend/MyTime.Api/MyTime.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /web/dist ./wwwroot
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "MyTime.Api.dll"]
