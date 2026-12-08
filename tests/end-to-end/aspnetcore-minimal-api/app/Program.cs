// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MinimalApiApp;

// The ASP.NET Core request pipeline, built once and driven by the wasi:http service handler.
// ApplicationBuilder composes the middleware directly: the endpoint-routing middleware is created
// through ActivatorUtilities' expression factory, which needs reflection delegate creation NetWasm
// does not provide yet. Routing here is a small path switch; the HTTP contract is ASP.NET Core's.
public static class WasmHosting
{
    private static readonly Lazy<Task<WasiHttpServer>> Pipeline = new(CreatePipeline, LazyThreadSafetyMode.ExecutionAndPublication);

    public static async Task<HttpResponseMessage> Handle(HttpRequestMessage request)
    {
        try
        {
            var server = await Pipeline.Value.ConfigureAwait(false);
            return await server.HandleAsync(request).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("Handle\n" + exception),
            };
        }
    }

    private static Task<WasiHttpServer> CreatePipeline()
    {
        try
        {
            NetWasmTypeRoots.Preserve();
        }
        catch (Exception exception)
        {
            throw new StageException("TypeRoots", exception);
        }

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.ClearProviders());
        var provider = services.BuildServiceProvider();
        var builder = new ApplicationBuilder(provider);
        builder.Run(async context =>
        {
            if (context.Request.Path == "/")
            {
                await Root(context);
            }
            else if (context.Request.Path == "/weatherforecast")
            {
                await Weather(context);
            }
            else if (context.Request.Path == "/openapi/v1.json")
            {
                await OpenApi(context);
            }
            else if (context.Request.Path == "/docs")
            {
                await Docs(context);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        });

        return Task.FromResult(new WasiHttpServer(builder.Build(), provider));
    }

    private static async Task Root(HttpContext context)
    {
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetBytes("Hello from ASP.NET Core Minimal API on NetWasm"));
    }

    private const string OpenApiDocument = """
        {
          "openapi": "3.1.0",
          "info": { "title": "Minimal API on NetWasm", "version": "1.0.0" },
          "paths": {
            "/weatherforecast": {
              "get": {
                "summary": "Get the five-day forecast",
                "responses": {
                  "200": {
                    "description": "A five-day forecast",
                    "content": {
                      "application/json": {
                        "schema": {
                          "type": "array",
                          "items": { "$ref": "#/components/schemas/WeatherForecast" }
                        }
                      }
                    }
                  }
                }
              }
            }
          },
          "components": {
            "schemas": {
              "WeatherForecast": {
                "type": "object",
                "properties": {
                  "date": { "type": "string", "format": "date" },
                  "temperatureC": { "type": "integer", "format": "int32" },
                  "summary": { "type": ["string", "null"] },
                  "temperatureF": { "type": "integer", "format": "int32" }
                }
              }
            }
          }
        }
        """;

    private static async Task OpenApi(HttpContext context)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(OpenApiDocument));
    }

    private static async Task Docs(HttpContext context)
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetBytes("""
            <!doctype html>
            <html>
            <head><meta charset="utf-8"><title>Minimal API on NetWasm</title></head>
            <body>
              <script id="api-reference" data-url="/openapi/v1.json"></script>
              <script src="https://cdn.jsdelivr.net/npm/@scalar/api-reference"></script>
            </body>
            </html>
            """));
    }

    private static async Task Weather(HttpContext context)
    {
        var summaries = new[]
        {
            "Freezing", "Bracing", "Chilly", "Cool", "Mild",
            "Warm", "Balmy", "Hot", "Sweltering", "Scorching",
        };
        var forecast = new WeatherForecast[5];
        for (var index = 0; index < forecast.Length; index++)
        {
            forecast[index] = new WeatherForecast(
                DateOnly.FromDateTime(DateTime.Now.AddDays(index + 1)),
                Random.Shared.Next(-20, 55),
                summaries[Random.Shared.Next(summaries.Length)]);
        }

        context.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(context.Response.Body, forecast, AppJsonContext.Default.WeatherForecastArray);
    }
}

public sealed record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}

[JsonSerializable(typeof(WeatherForecast[]))]
internal sealed partial class AppJsonContext : JsonSerializerContext
{
}

public static class Program
{
    // The component is entered through WasmHosting.Handle; this entry point exists so the SDK can
    // build the app as an executable while the WASI export drives the pipeline.
    public static void Main(string[] args)
    {
    }
}
