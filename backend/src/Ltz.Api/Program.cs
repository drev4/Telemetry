using Ltz.Api;
using Ltz.Ingest.Core;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddJsonConsole();

builder.Services.AddIngestCore(builder.Configuration);
builder.Services.AddSingleton<StatusCache>();
builder.Services.AddSingleton<LiveMqttService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<LiveMqttService>());
builder.Services.AddSignalR();
builder.Services.AddOpenApi(o =>
{
    o.AddDocumentTransformer((doc, _, _) =>
    {
        doc.Components ??= new OpenApiComponents();
        doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        doc.Components.SecuritySchemes["ApiKey"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header, Name = ApiKey.Header,
        };
        return Task.CompletedTask;
    });
    o.AddOperationTransformer((op, ctx, _) =>
    {
        if (ctx.Description.ActionDescriptor.EndpointMetadata.OfType<RequiresApiKey>().Any())
            op.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("ApiKey", ctx.Document)] = [] }];
        return Task.CompletedTask;
    });
});

var app = builder.Build();
app.MapOpenApi();
app.MapScalarApiReference();
app.MapHub<LiveHub>("/hubs/live");
app.MapEndpoints();
app.Run();

public partial class Program;
