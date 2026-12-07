// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Text.Json.Serialization;

namespace MudSample.Pages;

// The Weather page's data, as a fully trimmed/NativeAOT application would define it: the page passes this type's
// JsonTypeInfo to GetFromJsonAsync instead of asking a reflection resolver for metadata.
public sealed class WeatherForecast
{
    public DateOnly Date { get; set; }

    public int TemperatureC { get; set; }

    public string? Summary { get; set; }

    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}

// Metadata for the template's weather.json (camelCase, case-insensitive), generated at build time. It is the app-side
// companion to MudInteropJsonContext, which stays separate: this one covers the Weather page's DTO only.
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Default,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(WeatherForecast[]))]
internal sealed partial class WeatherJsonContext : JsonSerializerContext
{
}
