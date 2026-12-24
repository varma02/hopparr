FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY translations/ translations/
COPY src/Hopparr.Contracts/ src/Hopparr.Contracts/
COPY src/Hopparr.Server/ src/Hopparr.Server/
RUN dotnet publish src/Hopparr.Server -c Release --use-current-runtime --no-self-contained -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
# The first one also connects the image with the repository on GitHub.
LABEL org.opencontainers.image.source=https://github.com/varma02/hopparr \
      org.opencontainers.image.licenses=GPL-3.0-only
# Hungarian text and nCore's time zone. The base image leaves both out and turns culture support off.
RUN apk add --no-cache icu-libs icu-data-full tzdata
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false HOPPARR_DATA_PATH=/data
# Also the folder ASP.NET watches for settings files; from / it would watch every download.
WORKDIR /app
COPY --from=build /app ./
# Open to every user, so that a new volume works with any `user:` in compose.
RUN mkdir -m 777 /data
VOLUME /data
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s CMD wget -qO /dev/null http://127.0.0.1:8080/health
ENTRYPOINT ["dotnet", "Hopparr.Server.dll"]
