FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore backend/Services/VacancyCollectorService/VacancyCollectorService.Api/VacancyCollectorService.Api.csproj
RUN dotnet publish backend/Services/VacancyCollectorService/VacancyCollectorService.Api/VacancyCollectorService.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "VacancyCollectorService.Api.dll"]
