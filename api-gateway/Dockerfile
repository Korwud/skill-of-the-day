FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY api-gateway/src/ApiGateway/ApiGateway.csproj api-gateway/src/ApiGateway/
COPY backend/Directory.Packages.props backend/
COPY backend/Shared/Core/Core.csproj backend/Shared/Core/
RUN dotnet restore api-gateway/src/ApiGateway/ApiGateway.csproj
COPY api-gateway/src api-gateway/src
COPY backend/Shared/Core backend/Shared/Core
RUN dotnet publish api-gateway/src/ApiGateway/ApiGateway.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=15s --retries=3 CMD ["dotnet", "ApiGateway.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "ApiGateway.dll"]
