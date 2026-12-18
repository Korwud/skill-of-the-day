using Core.Web;
using VacancyProcessingService.Infrastructure.Configurations;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProcessingInfrastructure(builder.Configuration);

var app = builder.BuildCommonWebApp();

app.Run();