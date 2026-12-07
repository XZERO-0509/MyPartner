using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using MyPartner.Core.Repositories;
using MyPartner.Core.Weather;

namespace MyPartner.Host.Services;

/// <summary>
/// Keyless Open-Meteo weather, air-quality, geocoding, and IP geolocation service
/// providing full current conditions, hourly/7-day forecasts, and live UI push updates.
/// </summary>
internal sealed class WeatherService : IWeatherHostService, IDisposable
{
    private const string IpGeoUrl = "https://ipwho.is/";
    private const string ForecastApiBase = "https://api.open-meteo.com/v1/forecast";
    private const string AirQualityApiBase = "https://air-quality-api.open-meteo.com/v1/air-quality";
    private const string GeocodingApiBase = "https://geocoding-api.open-meteo.com/v1/search";

    private static readonly WeatherLocation DefaultFallbackLocation = new(
        City: "Jakarta",
        Region: "DKI Jakarta",
        Country: "Indonesia",
        Latitude: -6.2088,
        Longitude: 106.8456,
        Timezone: "Asia/Jakarta",
        IsAutoDetected: true);

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly SettingsRepository _settingsRepository;
    private readonly Func<HostSettingsSnapshot> _getSettings;
    private readonly Action<HostSettingsSnapshot> _onSettingsUpdated;
    private readonly Action<string, object> _broadcastWeather;
    private readonly SemaphoreSlim? _dbGate;
    private readonly SemaphoreSlim _fetchLock = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();

    private WeatherLocation? _cachedAutoLocation;
    private DateTimeOffset _autoLocationFetchedAt;
    private WeatherSnapshot? _cachedWeather;
    private Task? _backgroundLoopTask;

    public WeatherService(
        SettingsRepository settingsRepository,
        Func<HostSettingsSnapshot> getSettings,
        Action<HostSettingsSnapshot> onSettingsUpdated,
        Action<string, object> broadcastWeather,
        SemaphoreSlim? dbGate = null,
        HttpMessageHandler? handler = null)
    {
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _getSettings = getSettings ?? throw new ArgumentNullException(nameof(getSettings));
        _onSettingsUpdated = onSettingsUpdated ?? throw new ArgumentNullException(nameof(onSettingsUpdated));
        _broadcastWeather = broadcastWeather ?? throw new ArgumentNullException(nameof(broadcastWeather));
        _dbGate = dbGate;

        _ownsHttp = handler is null;
        HttpMessageHandler effective = handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(8),
        };
        _http = new HttpClient(effective, disposeHandler: handler is null)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    public WeatherSnapshot? LatestSnapshot => _cachedWeather;

    public void Start()
    {
        if (_backgroundLoopTask is not null)
        {
            return;
        }

        _backgroundLoopTask = Task.Run(() => RunPeriodicRefreshAsync(_disposeCts.Token));
    }

    public async Task<WeatherSnapshot> GetWeatherAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        await _fetchLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceRefresh &&
                _cachedWeather is not null &&
                !_cachedWeather.IsFallbackData &&
                (DateTimeOffset.UtcNow - _cachedWeather.UpdatedAt) < TimeSpan.FromMinutes(10))
            {
                return _cachedWeather;
            }

            HostSettingsSnapshot settings = _getSettings();
            WeatherLocation location = await ResolveTargetLocationAsync(settings, cancellationToken).ConfigureAwait(false);

            WeatherSnapshot snapshot = await FetchOpenMeteoSnapshotAsync(location, cancellationToken).ConfigureAwait(false);
            _cachedWeather = snapshot;
            if (!snapshot.IsFallbackData)
            {
                _broadcastWeather("weather:state", snapshot);
            }

            return snapshot;
        }
        finally
        {
            _fetchLock.Release();
        }
    }

    public async Task<IReadOnlyList<WeatherLocation>> SearchLocationsAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        string trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length < 2)
        {
            return [];
        }

        string url = $"{GeocodingApiBase}?name={Uri.EscapeDataString(trimmed)}&count=8&language=id&format=json";
        try
        {
            using HttpResponseMessage res = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return [];
            }

            string json = await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out JsonElement resultsEl) ||
                resultsEl.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            List<WeatherLocation> locations = [];
            foreach (JsonElement item in resultsEl.EnumerateArray())
            {
                string? name = ReadJsonString(item, "name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                double lat = ReadJsonDouble(item, "latitude", double.NaN);
                double lon = ReadJsonDouble(item, "longitude", double.NaN);
                if (!double.IsFinite(lat) || !double.IsFinite(lon))
                {
                    continue;
                }

                locations.Add(new WeatherLocation(
                    City: name.Trim(),
                    Region: ReadJsonString(item, "admin1") ?? string.Empty,
                    Country: ReadJsonString(item, "country") ?? string.Empty,
                    Latitude: lat,
                    Longitude: lon,
                    Timezone: ReadJsonString(item, "timezone") ?? "auto",
                    IsAutoDetected: false));
            }

            return locations;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return [];
        }
    }

    public async Task<WeatherSnapshot> SetLocationAsync(
        WeatherLocation? location,
        CancellationToken cancellationToken = default)
    {
        await RunWithDbGateAsync(async ct =>
        {
            if (location is null)
            {
                await SaveSettingAsync("weatherLocationMode", "auto", ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomCity", string.Empty, ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomRegion", string.Empty, ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomCountry", string.Empty, ct).ConfigureAwait(false);
            }
            else
            {
                await SaveSettingAsync("weatherLocationMode", "custom", ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomCity", location.City, ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomRegion", location.Region, ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomCountry", location.Country, ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomLat", location.Latitude, ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomLon", location.Longitude, ct).ConfigureAwait(false);
                await SaveSettingAsync("weatherCustomTimezone", location.Timezone, ct).ConfigureAwait(false);
            }

            IReadOnlyDictionary<string, JsonElement> all = await _settingsRepository.GetAllAsync(ct).ConfigureAwait(false);
            HostSettingsSnapshot refreshed = HostSettingsSnapshot.FromDictionary(all);
            _onSettingsUpdated(refreshed);
        }, cancellationToken).ConfigureAwait(false);

        _cachedWeather = null;
        return await GetWeatherAsync(forceRefresh: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<WeatherLocation> ResolveTargetLocationAsync(
        HostSettingsSnapshot settings,
        CancellationToken cancellationToken)
    {
        if (string.Equals(settings.WeatherLocationMode, "custom", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(settings.WeatherCustomCity) &&
            settings.WeatherCustomLat.HasValue &&
            settings.WeatherCustomLon.HasValue)
        {
            return new WeatherLocation(
                settings.WeatherCustomCity,
                settings.WeatherCustomRegion,
                settings.WeatherCustomCountry,
                settings.WeatherCustomLat.Value,
                settings.WeatherCustomLon.Value,
                string.IsNullOrWhiteSpace(settings.WeatherCustomTimezone) ? "auto" : settings.WeatherCustomTimezone,
                IsAutoDetected: false);
        }

        if (_cachedAutoLocation is not null &&
            (DateTimeOffset.UtcNow - _autoLocationFetchedAt) < TimeSpan.FromHours(2))
        {
            return _cachedAutoLocation;
        }

        try
        {
            using HttpResponseMessage res = await _http.GetAsync(IpGeoUrl, cancellationToken).ConfigureAwait(false);
            if (res.IsSuccessStatusCode)
            {
                string json = await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;
                bool ok = !root.TryGetProperty("success", out JsonElement okEl) || okEl.ValueKind != JsonValueKind.False;
                string? city = ReadJsonString(root, "city");
                double lat = ReadJsonDouble(root, "latitude", double.NaN);
                double lon = ReadJsonDouble(root, "longitude", double.NaN);

                if (ok && !string.IsNullOrWhiteSpace(city) && double.IsFinite(lat) && double.IsFinite(lon))
                {
                    string tz = "auto";
                    if (root.TryGetProperty("timezone", out JsonElement tzEl) && tzEl.ValueKind == JsonValueKind.Object)
                    {
                        tz = ReadJsonString(tzEl, "id") ?? "auto";
                    }

                    _cachedAutoLocation = new WeatherLocation(
                        city.Trim(),
                        ReadJsonString(root, "region") ?? string.Empty,
                        ReadJsonString(root, "country") ?? string.Empty,
                        lat,
                        lon,
                        tz,
                        IsAutoDetected: true);
                    _autoLocationFetchedAt = DateTimeOffset.UtcNow;
                    return _cachedAutoLocation;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            // Fall through cleanly to default location.
        }

        return _cachedAutoLocation ?? DefaultFallbackLocation;
    }

    private async Task<WeatherSnapshot> FetchOpenMeteoSnapshotAsync(
        WeatherLocation location,
        CancellationToken cancellationToken)
    {
        string latStr = location.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        string lonStr = location.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
        string tzStr = Uri.EscapeDataString(string.IsNullOrWhiteSpace(location.Timezone) ? "auto" : location.Timezone);

        string forecastUrl =
            $"{ForecastApiBase}?latitude={latStr}&longitude={lonStr}" +
            "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,precipitation,rain,weather_code,cloud_cover,surface_pressure,wind_speed_10m,wind_direction_10m,wind_gusts_10m" +
            "&hourly=temperature_2m,precipitation_probability,weather_code,is_day,visibility,uv_index" +
            "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,uv_index_max,precipitation_probability_max" +
            $"&timezone={tzStr}&forecast_days=7";

        string aqiUrl =
            $"{AirQualityApiBase}?latitude={latStr}&longitude={lonStr}&current=us_aqi,pm2_5,pm10&timezone={tzStr}";

        try
        {
            Task<string?> forecastTask = FetchJsonStringAsync(forecastUrl, cancellationToken);
            Task<string?> aqiTask = FetchJsonStringAsync(aqiUrl, cancellationToken);
            await Task.WhenAll(forecastTask, aqiTask).ConfigureAwait(false);

            string? forecastJson = await forecastTask.ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(forecastJson))
            {
                return BuildFallbackSnapshot(location, "Tidak dapat memuat data cuaca dari Open-Meteo.");
            }

            (int? usAqi, double? pm25, double? pm10) = ParseAqi(await aqiTask.ConfigureAwait(false));
            return ParseForecastJson(location, forecastJson, usAqi, pm25, pm10);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return BuildFallbackSnapshot(location, $"Koneksi cuaca gagal: {ex.Message}");
        }
    }

    private async Task<string?> FetchJsonStringAsync(string url, CancellationToken ct)
    {
        try
        {
            using HttpResponseMessage res = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            return await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    private static (int? UsAqi, double? Pm25, double? Pm10) ParseAqi(string? aqiJson)
    {
        if (string.IsNullOrWhiteSpace(aqiJson))
        {
            return (null, null, null);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(aqiJson);
            if (!doc.RootElement.TryGetProperty("current", out JsonElement cur) ||
                cur.ValueKind != JsonValueKind.Object)
            {
                return (null, null, null);
            }

            int? aqi = cur.TryGetProperty("us_aqi", out JsonElement aqiEl) && aqiEl.TryGetInt32(out int aqiVal)
                ? aqiVal
                : null;
            double? pm25 = ReadJsonNullableDouble(cur, "pm2_5");
            double? pm10 = ReadJsonNullableDouble(cur, "pm10");
            return (aqi, pm25, pm10);
        }
        catch (JsonException)
        {
            return (null, null, null);
        }
    }

    private static WeatherSnapshot ParseForecastJson(
        WeatherLocation location,
        string forecastJson,
        int? usAqi,
        double? pm25,
        double? pm10)
    {
        using JsonDocument doc = JsonDocument.Parse(forecastJson);
        JsonElement root = doc.RootElement;

        string resolvedTimezone = ReadJsonString(root, "timezone") ?? location.Timezone;
        WeatherLocation effectiveLocation = location with { Timezone = resolvedTimezone };

        JsonElement current = root.GetProperty("current");
        string currentTimeIso = ReadJsonString(current, "time") ?? string.Empty;
        double tempC = ReadJsonDouble(current, "temperature_2m", 0);
        double apparentC = ReadJsonDouble(current, "apparent_temperature", tempC);
        int humidity = ReadJsonInt(current, "relative_humidity_2m", 0);
        bool isDay = ReadJsonInt(current, "is_day", 1) == 1;
        double precip = ReadJsonDouble(current, "precipitation", 0);
        double rain = ReadJsonDouble(current, "rain", 0);
        int weatherCode = ReadJsonInt(current, "weather_code", 0);
        int cloudCover = ReadJsonInt(current, "cloud_cover", 0);
        double pressure = ReadJsonDouble(current, "surface_pressure", 1013);
        double windSpeed = ReadJsonDouble(current, "wind_speed_10m", 0);
        int windDir = ReadJsonInt(current, "wind_direction_10m", 0);
        double windGusts = ReadJsonDouble(current, "wind_gusts_10m", windSpeed);

        (string conditionKind, string conditionLabel) = WeatherConditionHelper.MapWmoCode(weatherCode);

        List<WeatherHourlyPoint> hourly = [];
        double currentVisibilityKm = 10.0;
        double currentUv = 0.0;

        if (root.TryGetProperty("hourly", out JsonElement hourlyEl) &&
            hourlyEl.ValueKind == JsonValueKind.Object)
        {
            string[] hTimes = ReadStringArray(hourlyEl, "time");
            double[] hTemps = ReadDoubleArray(hourlyEl, "temperature_2m");
            int[] hCodes = ReadIntArray(hourlyEl, "weather_code");
            int[] hDays = ReadIntArray(hourlyEl, "is_day");
            int[] hProbs = ReadIntArray(hourlyEl, "precipitation_probability");
            double[] hVis = ReadDoubleArray(hourlyEl, "visibility");
            double[] hUv = ReadDoubleArray(hourlyEl, "uv_index");

            int startIdx = FindCurrentHourIndex(hTimes, currentTimeIso);
            if (startIdx >= 0)
            {
                if (startIdx < hVis.Length && hVis[startIdx] > 0)
                {
                    currentVisibilityKm = Math.Round(hVis[startIdx] / 1000.0, 1);
                }

                if (startIdx < hUv.Length)
                {
                    currentUv = Math.Round(hUv[startIdx], 1);
                }

                int endIdx = Math.Min(hTimes.Length, startIdx + 24);
                for (int i = startIdx; i < endIdx; i++)
                {
                    int code = i < hCodes.Length ? hCodes[i] : weatherCode;
                    (string kind, _) = WeatherConditionHelper.MapWmoCode(code);
                    hourly.Add(new WeatherHourlyPoint(
                        TimeIso: hTimes[i],
                        TemperatureC: i < hTemps.Length ? hTemps[i] : tempC,
                        WeatherCode: code,
                        ConditionKind: kind,
                        IsDay: i >= hDays.Length || hDays[i] == 1,
                        PrecipitationProbability: i < hProbs.Length ? hProbs[i] : 0));
                }
            }
        }

        List<WeatherDailyPoint> daily = [];
        if (root.TryGetProperty("daily", out JsonElement dailyEl) &&
            dailyEl.ValueKind == JsonValueKind.Object)
        {
            string[] dDates = ReadStringArray(dailyEl, "time");
            int[] dCodes = ReadIntArray(dailyEl, "weather_code");
            double[] dMax = ReadDoubleArray(dailyEl, "temperature_2m_max");
            double[] dMin = ReadDoubleArray(dailyEl, "temperature_2m_min");
            string[] dSunrise = ReadStringArray(dailyEl, "sunrise");
            string[] dSunset = ReadStringArray(dailyEl, "sunset");
            double[] dUvMax = ReadDoubleArray(dailyEl, "uv_index_max");
            int[] dProbMax = ReadIntArray(dailyEl, "precipitation_probability_max");

            for (int i = 0; i < dDates.Length; i++)
            {
                int code = i < dCodes.Length ? dCodes[i] : weatherCode;
                (string kind, string label) = WeatherConditionHelper.MapWmoCode(code);
                daily.Add(new WeatherDailyPoint(
                    DateIso: dDates[i],
                    WeatherCode: code,
                    ConditionKind: kind,
                    ConditionLabel: label,
                    TempMaxC: i < dMax.Length ? dMax[i] : tempC,
                    TempMinC: i < dMin.Length ? dMin[i] : tempC,
                    PrecipitationProbabilityMax: i < dProbMax.Length ? dProbMax[i] : 0,
                    UvIndexMax: i < dUvMax.Length ? dUvMax[i] : 0,
                    SunriseIso: i < dSunrise.Length ? dSunrise[i] : string.Empty,
                    SunsetIso: i < dSunset.Length ? dSunset[i] : string.Empty));
            }
        }

        WeatherDailyPoint? today = daily.Count > 0 ? daily[0] : null;
        return new WeatherSnapshot(
            Location: effectiveLocation,
            TemperatureC: Math.Round(tempC, 1),
            ApparentTemperatureC: Math.Round(apparentC, 1),
            TempMaxC: Math.Round(today?.TempMaxC ?? tempC, 1),
            TempMinC: Math.Round(today?.TempMinC ?? tempC, 1),
            WeatherCode: weatherCode,
            ConditionKind: conditionKind,
            ConditionLabel: conditionLabel,
            IsDay: isDay,
            HumidityPercent: humidity,
            CloudCoverPercent: cloudCover,
            WindSpeedKmh: Math.Round(windSpeed, 1),
            WindDirectionDeg: windDir,
            WindGustsKmh: Math.Round(windGusts, 1),
            PressureHpa: Math.Round(pressure, 0),
            PrecipitationMm: Math.Round(precip, 1),
            RainMm: Math.Round(rain, 1),
            VisibilityKm: currentVisibilityKm,
            UvIndex: currentUv > 0 ? currentUv : Math.Round(today?.UvIndexMax ?? 0, 1),
            UsAqi: usAqi,
            Pm25: pm25,
            Pm10: pm10,
            SunriseIso: today?.SunriseIso ?? string.Empty,
            SunsetIso: today?.SunsetIso ?? string.Empty,
            Hourly: hourly,
            Daily: daily,
            UpdatedAt: DateTimeOffset.UtcNow,
            IsFallbackData: false);
    }

    private static WeatherSnapshot BuildFallbackSnapshot(WeatherLocation location, string message) =>
        new(
            Location: location,
            TemperatureC: 27,
            ApparentTemperatureC: 29,
            TempMaxC: 31,
            TempMinC: 24,
            WeatherCode: 2,
            ConditionKind: "partlyCloudy",
            ConditionLabel: "Data Cuaca Offline",
            IsDay: DateTime.Now.Hour is >= 6 and < 18,
            HumidityPercent: 70,
            CloudCoverPercent: 40,
            WindSpeedKmh: 8,
            WindDirectionDeg: 90,
            WindGustsKmh: 12,
            PressureHpa: 1011,
            PrecipitationMm: 0,
            RainMm: 0,
            VisibilityKm: 10,
            UvIndex: 3,
            UsAqi: null,
            Pm25: null,
            Pm10: null,
            SunriseIso: string.Empty,
            SunsetIso: string.Empty,
            Hourly: [],
            Daily: [],
            UpdatedAt: DateTimeOffset.UtcNow,
            IsFallbackData: true,
            ErrorMessage: message);

    private static int FindCurrentHourIndex(string[] hourlyTimes, string currentTimeIso)
    {
        if (hourlyTimes.Length == 0)
        {
            return -1;
        }

        string hourPrefix = currentTimeIso.Length >= 13 ? currentTimeIso[..13] : string.Empty;
        if (!string.IsNullOrEmpty(hourPrefix))
        {
            for (int i = 0; i < hourlyTimes.Length; i++)
            {
                if (hourlyTimes[i].StartsWith(hourPrefix, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        return 0;
    }

    private async Task RunPeriodicRefreshAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                _ = await GetWeatherAsync(forceRefresh: true, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SaveSettingAsync<T>(string key, T value, CancellationToken ct)
    {
        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(value));
        await _settingsRepository.SetAsync(key, doc.RootElement.Clone(), ct).ConfigureAwait(false);
    }

    private async Task RunWithDbGateAsync(Func<CancellationToken, Task> op, CancellationToken ct)
    {
        if (_dbGate is null)
        {
            await op(ct).ConfigureAwait(false);
            return;
        }

        await _dbGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await op(ct).ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private static string? ReadJsonString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static double ReadJsonDouble(JsonElement obj, string prop, double fallback) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double val)
            ? val
            : fallback;

    private static double? ReadJsonNullableDouble(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double val)
            ? Math.Round(val, 1)
            : null;

    private static int ReadJsonInt(JsonElement obj, string prop, int fallback)
    {
        if (obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetInt32(out int val))
            {
                return val;
            }

            if (el.TryGetDouble(out double d))
            {
                return (int)Math.Round(d);
            }
        }

        return fallback;
    }

    private static string[] ReadStringArray(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<string> list = new(arr.GetArrayLength());
        foreach (JsonElement el in arr.EnumerateArray())
        {
            list.Add(el.ValueKind == JsonValueKind.String ? (el.GetString() ?? string.Empty) : string.Empty);
        }

        return [.. list];
    }

    private static double[] ReadDoubleArray(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<double> list = new(arr.GetArrayLength());
        foreach (JsonElement el in arr.EnumerateArray())
        {
            list.Add(el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double d) ? d : 0);
        }

        return [.. list];
    }

    private static int[] ReadIntArray(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<int> list = new(arr.GetArrayLength());
        foreach (JsonElement el in arr.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v))
            {
                list.Add(v);
            }
            else if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double d))
            {
                list.Add((int)Math.Round(d));
            }
            else
            {
                list.Add(0);
            }
        }

        return [.. list];
    }

    public void Dispose()
    {
        _disposeCts.Cancel();
        _fetchLock.Dispose();
        _disposeCts.Dispose();
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
