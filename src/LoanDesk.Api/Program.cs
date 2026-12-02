using System.Text.Json.Serialization;
using LoanDesk.Api.Endpoints;
using LoanDesk.Api.Http;
using LoanDesk.Application;
using LoanDesk.Application.Abstractions;
using LoanDesk.Infrastructure;
using LoanDesk.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapOpenApi();

app.MapBorrowerEndpoints();
app.MapLoanEndpoints();
app.MapPaymentEndpoints();
app.MapServicingEndpoints();

await app.Services.InitialiseDatabaseAsync();
await app.RunAsync();
