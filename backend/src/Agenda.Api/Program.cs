using Agenda.Api.Controllers;
using Agenda.Api.Data;
using Agenda.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AgendaDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=agenda.db"));

// TimeProvider injetável: os testes avançam o relógio (29 dias vs 31 dias) sem Thread.Sleep.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ContactService>();
builder.Services.AddScoped<CsvImportService>();
builder.Services.AddHostedService<PurgeBackgroundService>();

builder.Services.AddControllers(o => o.Filters.Add<DomainExceptionFilter>());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// EnsureCreated: pragmático para o desafio (zero-config). Em produção: migrations (dotnet ef migrations add ...).
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<AgendaDbContext>().Database.EnsureCreated();

app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();

app.Run();

// Necessário para WebApplicationFactory<Program> nos testes de integração.
public partial class Program { }
