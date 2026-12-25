FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json .
COPY backend/Directory.Packages.props backend/
COPY backend/Shared/Core backend/Shared/Core
COPY backend/Shared/VacancyLevels backend/Shared/VacancyLevels
COPY backend/Services/VacancyProcessingService backend/Services/VacancyProcessingService
RUN dotnet publish backend/Services/VacancyProcessingService/VacancyProcessingService.Api/VacancyProcessingService.Api.csproj -c Release -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "VacancyProcessingService.Api.dll"]
