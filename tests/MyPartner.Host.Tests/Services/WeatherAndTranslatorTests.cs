using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Repositories;
using MyPartner.Core.Storage;
using MyPartner.Core.Weather;
using MyPartner.Host.Services;
using MyPartner.Host.Services.Ai;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class WeatherAndTranslatorTests
{
    [Fact]
    public async Task WeatherService_ParsesOpenMeteoForecastAqiAndCitySearch()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mp-wx-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            AppStoragePaths paths = AppStoragePaths.Resolve(tempDir);
            await using SqliteConnection conn = await MyPartnerDatabase.InitializeAsync(paths.DbPath);
            var settingsRepo = new SettingsRepository(conn);

            using var handler = new StubHttpHandler((req, _) =>
            {
                string url = req.RequestUri?.AbsoluteUri ?? string.Empty;
                if (url.Contains("ipwho.is", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"success":true,"city":"Bandung","region":"West Java","country":"Indonesia","latitude":-6.9175,"longitude":107.6191,"timezone":{"id":"Asia/Jakarta"}}""",
                            Encoding.UTF8,
                            "application/json"),
                    });
                }

                if (url.Contains("api.open-meteo.com/v1/forecast", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """
                            {
                              "timezone": "Asia/Jakarta",
                              "current": {
                                "time": "2026-12-07T12:00",
                                "temperature_2m": 24.4,
                                "relative_humidity_2m": 82,
                                "apparent_temperature": 26.1,
                                "is_day": 1,
                                "precipitation": 1.2,
                                "rain": 1.2,
                                "weather_code": 63,
                                "cloud_cover": 88,
                                "surface_pressure": 1009,
                                "wind_speed_10m": 14.5,
                                "wind_direction_10m": 210,
                                "wind_gusts_10m": 25.0
                              },
                              "hourly": {
                                "time": ["2026-12-07T12:00", "2026-12-07T13:00"],
                                "temperature_2m": [24.4, 25.0],
                                "precipitation_probability": [80, 65],
                                "weather_code": [63, 3],
                                "is_day": [1, 1],
                                "visibility": [8500, 10000],
                                "uv_index": [4.2, 5.1]
                              },
                              "daily": {
                                "time": ["2026-12-07"],
                                "weather_code": [63],
                                "temperature_2m_max": [27.0],
                                "temperature_2m_min": [20.5],
                                "sunrise": ["2026-12-07T05:32"],
                                "sunset": ["2026-12-07T17:58"],
                                "uv_index_max": [7.5],
                                "precipitation_probability_max": [85]
                              }
                            }
                            """,
                            Encoding.UTF8,
                            "application/json"),
                    });
                }

                if (url.Contains("air-quality-api.open-meteo.com", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"current":{"us_aqi":42,"pm2_5":11.4,"pm10":19.2}}""",
                            Encoding.UTF8,
                            "application/json"),
                    });
                }

                if (url.Contains("geocoding-api.open-meteo.com", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"results":[{"name":"Tokyo","admin1":"Tokyo","country":"Japan","latitude":35.6895,"longitude":139.6917,"timezone":"Asia/Tokyo"}]}""",
                            Encoding.UTF8,
                            "application/json"),
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            HostSettingsSnapshot currentSettings = HostSettingsSnapshot.Default;
            WeatherSnapshot? pushed = null;
            using var weatherService = new WeatherService(
                settingsRepo,
                getSettings: () => currentSettings,
                onSettingsUpdated: s => currentSettings = s,
                broadcastWeather: (_, payload) => pushed = payload as WeatherSnapshot,
                handler: handler);

            WeatherSnapshot snap = await weatherService.GetWeatherAsync(forceRefresh: true);
            Assert.False(snap.IsFallbackData);
            Assert.Equal("Bandung", snap.Location.City);
            Assert.Equal("rain", snap.ConditionKind);
            Assert.Equal("Hujan", snap.ConditionLabel);
            Assert.Equal(24.4, snap.TemperatureC);
            Assert.Equal(42, snap.UsAqi);
            Assert.Equal(8.5, snap.VisibilityKm);
            Assert.Equal(2, snap.Hourly.Count);
            Assert.Single(snap.Daily);
            Assert.NotNull(pushed);

            IReadOnlyList<WeatherLocation> cities = await weatherService.SearchLocationsAsync("Tokyo");
            Assert.Single(cities);
            Assert.Equal("Tokyo", cities[0].City);

            (string kindThunder, _) = WeatherConditionHelper.MapWmoCode(95);
            Assert.Equal("thunderstorm", kindThunder);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task KeylessTranslator_ParsesGoogleGtxWithNuanceAndFallsBackToMyMemory()
    {
        Assert.Equal("ja", KeylessTranslatorService.ResolveLanguageCode("Japanese Keigo (敬語)", "id"));
        Assert.Equal("ja", KeylessTranslatorService.ResolveLanguageCode("Casual Japanese", "id"));
        Assert.Equal("en", KeylessTranslatorService.ResolveLanguageCode("Academic English", "id"));
        Assert.Equal("id", KeylessTranslatorService.ResolveLanguageCode("Formal Indonesian", "en"));
        Assert.Equal("tl", KeylessTranslatorService.ResolveLanguageCode("Tagalog / Filipino", "id"));
        Assert.Equal("la", KeylessTranslatorService.ResolveLanguageCode("Latin", "id"));
        Assert.Equal("cs", KeylessTranslatorService.ResolveLanguageCode("Czech", "id"));
        Assert.Equal("zh-TW", KeylessTranslatorService.ResolveLanguageCode("Chinese (Traditional)", "id"));
        Assert.Equal("今日はいい天気です", OfflineOcrHelper.CleanupCjkOcrText("今 日 は い い 天 気 で す"));
        Assert.Equal("Hello world", OfflineOcrHelper.CleanupCjkOcrText("Hello world"));

        HttpMethod? seenMethod = null;
        string? seenBody = null;
        using var googleHandler = new StubHttpHandler(async (req, _) =>
        {
            seenMethod = req.Method;
            seenBody = req.Content is not null ? await req.Content.ReadAsStringAsync() : null;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """[[["Apa kabar?","お元気ですか",null,"Ogenki desu ka"]],[["phrase",["How are you?","Halo"]]], "ja"]""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });
        using var translator = new KeylessTranslatorService(googleHandler);

        string withNuance = await translator.TranslateAsync("お元気ですか", "Japanese", "Indonesian", includeNuance: true);
        Assert.Equal(HttpMethod.Post, seenMethod);
        Assert.Contains("q=", seenBody);
        Assert.Contains("Apa kabar?", withNuance);
        Assert.Contains("Nuance & Vocabulary Breakdown", withNuance);
        Assert.Contains("Ogenki desu ka", withNuance);

        // Verify secondary Google clients5 neural fallback when gtx returns HTTP 503
        using var clients5Handler = new StubHttpHandler((req, _) =>
        {
            string url = req.RequestUri?.AbsoluteUri ?? string.Empty;
            if (url.Contains("clients5.google.com", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""[["Halo dunia yang indah","en"]]""", Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });
        using var clients5Translator = new KeylessTranslatorService(clients5Handler);
        string clients5Result = await clients5Translator.TranslateAsync("Beautiful world", "Auto-Detect", "Indonesian");
        Assert.Equal("Halo dunia yang indah", clients5Result);

        // Verify MyMemory fallback with Unicode script detection when both Google endpoints return 503
        string? myMemoryUri = null;
        using var fallbackHandler = new StubHttpHandler((req, _) =>
        {
            string url = req.RequestUri?.AbsoluteUri ?? string.Empty;
            if (url.Contains("translate.googleapis.com", StringComparison.Ordinal) ||
                url.Contains("clients5.google.com", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            myMemoryUri = url;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"responseData":{"translatedText":"Selamat pagi"}}""",
                    Encoding.UTF8,
                    "application/json"),
            });
        });
        using var fallbackTranslator = new KeylessTranslatorService(fallbackHandler);

        string fallbackResult = await fallbackTranslator.TranslateAsync("おはようございます", "Auto-Detect", "Indonesian");
        Assert.Equal("Selamat pagi", fallbackResult);
        Assert.Contains("langpair=ja%7Cid", myMemoryUri, StringComparison.OrdinalIgnoreCase);

        // Reject explicit MYMEMORY WARNING payloads rather than returning error text as a translation
        using var warningHandler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"responseData":{"translatedText":"MYMEMORY WARNING: INVALID LANGUAGE PAIR"}}""",
                Encoding.UTF8,
                "application/json"),
        }));
        using var warningTranslator = new KeylessTranslatorService(warningHandler);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            warningTranslator.TranslateAsync("Test", "English", "Indonesian"));
    }

    [Fact]
    public void HostSettingsSnapshot_ParsesIdleShowWeatherToggle()
    {
        Assert.False(HostSettingsSnapshot.Default.IdleShowWeather);

        using var doc = JsonDocument.Parse("true");
        var raw = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["idleShowWeather"] = doc.RootElement.Clone(),
        };

        HostSettingsSnapshot parsed = HostSettingsSnapshot.FromDictionary(raw);
        Assert.True(parsed.IdleShowWeather);
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
