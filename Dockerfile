FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Service/Service.csproj", "Service/"]
RUN dotnet restore "Service/Service.csproj"
COPY . .
WORKDIR "/src/Service"
RUN dotnet build "./Service.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
ARG BUILD_VERSION=0.0.0.0-dev
ARG GIT_SHA=
RUN VERSION="${BUILD_VERSION#v}" && if [ -n "$GIT_SHA" ]; then dotnet publish "./Service.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false /p:Version="$VERSION" /p:InformationalVersion="$VERSION+$GIT_SHA"; else dotnet publish "./Service.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false /p:Version="$VERSION" /p:InformationalVersion="$VERSION"; fi

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENV CONFIG_PATH="/config.json"
ENTRYPOINT ["dotnet", "PdfMasterIndex.Service.dll"]
