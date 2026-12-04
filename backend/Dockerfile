FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
ARG APP=Ltz.Ingest
COPY Directory.Build.props ./
# shortcut: restore runs after copying all sources (no csproj-only cache layer), to build any $APP; split if build time hurts
COPY src/ src/
RUN dotnet publish src/$APP/$APP.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ARG APP=Ltz.Ingest
ENV APP=$APP
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["sh", "-c", "exec dotnet $APP.dll"]
