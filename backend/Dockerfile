FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# csproj + props first so the restore layer is cached until dependencies change
COPY Directory.Build.props ./
COPY src/Ltz.Contracts/Ltz.Contracts.csproj src/Ltz.Contracts/
COPY src/Ltz.Ingest.Core/Ltz.Ingest.Core.csproj src/Ltz.Ingest.Core/
COPY src/Ltz.Ingest/Ltz.Ingest.csproj src/Ltz.Ingest/
RUN dotnet restore src/Ltz.Ingest/Ltz.Ingest.csproj
COPY src/ src/
RUN dotnet publish src/Ltz.Ingest/Ltz.Ingest.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Ltz.Ingest.dll"]
