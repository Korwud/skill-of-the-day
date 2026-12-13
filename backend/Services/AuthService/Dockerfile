FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY AuthService/AuthService.Api/AuthService.Api.csproj AuthService/AuthService.Api/
COPY AuthService/AuthService.Application/AuthService.Application.csproj AuthService/AuthService.Application/
COPY AuthService/AuthService.Infrastructure/AuthService.Infrastructure.csproj AuthService/AuthService.Infrastructure/
COPY ../../observability/ServiceDefaults/ServiceDefaults.csproj observability/ServiceDefaults/

RUN dotnet restore AuthService/AuthService.Api/AuthService.Api.csproj

COPY AuthService/ AuthService/
COPY ../../observability/ServiceDefaults/ observability/ServiceDefaults/

RUN dotnet publish AuthService/AuthService.Api/AuthService.Api.csproj \
    -c Release \
    -o /out \
    --no-restore \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN mkdir -p /var/lib/skill-day-auth && chown -R app:app /var/lib/skill-day-auth

COPY --from=build /out .

USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=3 CMD ["dotnet", "AuthService.Api.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "AuthService.Api.dll"]