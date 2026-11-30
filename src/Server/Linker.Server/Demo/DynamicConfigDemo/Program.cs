using DynamicConfigDemo.Config;
using DynamicConfigDemo.Extensions;
using DynamicConfigDemo.Services;
using Scalar.AspNetCore;

var builder =
    WebApplication.CreateBuilder(args);

LinkerBootstrapResult linker = await builder.AddLinkerAsync();
if (linker.TryGet<AppConfig>(out AppConfig? appConfig)
 && appConfig is not null
 && appConfig.ServerPort is > 0 and <= 65535)
{

    builder.WebHost.UseUrls(
        $"http://0.0.0.0:{appConfig.ServerPort}");
}

builder.Services.AddControllers();

builder.Services.AddOpenApi();

builder.Services.AddScoped<DemoService>();

var app =
    builder.Build();

app.MapOpenApi();

app.MapScalarApiReference();

app.MapControllers();

app.MapGet(
    "/",
    () => "DynamicConfigDemo is running.");

await app.RunAsync();