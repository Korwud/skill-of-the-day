using VacancyService.Infrastructure.Configurations;
using Core.Web;

Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddVacancyInfrastructure(builder.Configuration);

var app = builder.BuildCommonWebApp();

app.Run();