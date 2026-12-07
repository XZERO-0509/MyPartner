namespace MyPartner.Core.Weather;

/// <summary>
/// Geocoded or IP-detected location for weather queries.
/// </summary>
public sealed record WeatherLocation(
    string City,
    string Region,
    string Country,
    double Latitude,
    double Longitude,
    string Timezone,
    bool IsAutoDetected = false);

/// <summary>
/// Single hourly weather forecast point.
/// </summary>
public sealed record WeatherHourlyPoint(
    string TimeIso,
    double TemperatureC,
    int WeatherCode,
    string ConditionKind,
    bool IsDay,
    int PrecipitationProbability);

/// <summary>
/// Single daily weather forecast point.
/// </summary>
public sealed record WeatherDailyPoint(
    string DateIso,
    int WeatherCode,
    string ConditionKind,
    string ConditionLabel,
    double TempMaxC,
    double TempMinC,
    int PrecipitationProbabilityMax,
    double UvIndexMax,
    string SunriseIso,
    string SunsetIso);

/// <summary>
/// Full weather, air-quality, hourly, and 7-day forecast snapshot pushed to UI surfaces.
/// </summary>
public sealed record WeatherSnapshot(
    WeatherLocation Location,
    double TemperatureC,
    double ApparentTemperatureC,
    double TempMaxC,
    double TempMinC,
    int WeatherCode,
    string ConditionKind,
    string ConditionLabel,
    bool IsDay,
    int HumidityPercent,
    int CloudCoverPercent,
    double WindSpeedKmh,
    int WindDirectionDeg,
    double WindGustsKmh,
    double PressureHpa,
    double PrecipitationMm,
    double RainMm,
    double VisibilityKm,
    double UvIndex,
    int? UsAqi,
    double? Pm25,
    double? Pm10,
    string SunriseIso,
    string SunsetIso,
    IReadOnlyList<WeatherHourlyPoint> Hourly,
    IReadOnlyList<WeatherDailyPoint> Daily,
    DateTimeOffset UpdatedAt,
    bool IsFallbackData = false,
    string? ErrorMessage = null);

/// <summary>
/// Native weather, city search, and location persistence service contract.
/// </summary>
public interface IWeatherHostService
{
    Task<WeatherSnapshot> GetWeatherAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WeatherLocation>> SearchLocationsAsync(string query, CancellationToken cancellationToken = default);
    Task<WeatherSnapshot> SetLocationAsync(WeatherLocation? location, CancellationToken cancellationToken = default);
}

/// <summary>
/// Maps WMO 4677 weather interpretation codes into animation kinds and localized labels.
/// </summary>
public static class WeatherConditionHelper
{
    public static (string ConditionKind, string ConditionLabel) MapWmoCode(int code) => code switch
    {
        0 or 1 => ("clear", code == 0 ? "Cerah" : "Cerah Berawan"),
        2 => ("partlyCloudy", "Berawan Sebagian"),
        3 => ("cloudy", "Mendung"),
        45 or 48 => ("fog", "Berkabut"),
        51 or 53 or 55 or 56 or 57 => ("drizzle", "Gerimis"),
        61 or 63 or 66 or 80 or 81 => ("rain", "Hujan"),
        65 or 67 or 82 => ("rain", "Hujan Lebat"),
        71 or 73 or 75 or 77 or 85 or 86 => ("snow", "Salju"),
        95 or 96 or 99 => ("thunderstorm", "Badai Petir"),
        _ => ("partlyCloudy", "Berawan"),
    };
}
