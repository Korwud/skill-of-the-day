using Core.Web;
using VacancyCollectorService.Infrastructure.Configurations;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCollectorInfrastructure(builder.Configuration);

var app = builder.BuildCommonWebApp();

app.Run();