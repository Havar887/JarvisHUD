using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

internal sealed record AnswerSource(string Label, string Location, string Excerpt)
{
    public override string ToString() => Label;
}

internal readonly record struct WeatherQuery(string City, int? DaysAhead, DayOfWeek? Weekday, DateOnly? Date,
    bool InvalidDate = false);

internal static class InformationTools
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    static InformationTools() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("JarvisHUD/1.0 (desktop assistant)");

    private static readonly Dictionary<string, DayOfWeek> Weekdays = new()
    {
        ["понедельник"] = DayOfWeek.Monday, ["вторник"] = DayOfWeek.Tuesday, ["среду"] = DayOfWeek.Wednesday,
        ["четверг"] = DayOfWeek.Thursday, ["пятницу"] = DayOfWeek.Friday, ["субботу"] = DayOfWeek.Saturday,
        ["воскресенье"] = DayOfWeek.Sunday
    };
    private static readonly Regex WeatherDay = new(
        @"(?:\bв +)?\b(?<day>послезавтра|завтра|сегодня|сейчас|вчера|понедельник|вторник|среду|четверг|пятницу|субботу|воскресенье|[0-9]{1,2}\.[0-9]{1,2}(?:\.[0-9]{4})?)(?![\p{L}0-9])");
    private static readonly Dictionary<string, string> CityForms = new()
    {
        ["ереване"] = "Ереван", ["еревана"] = "Ереван", ["гюмри"] = "Гюмри", ["москве"] = "Москва",
        ["москвы"] = "Москва", ["париже"] = "Париж", ["лондоне"] = "Лондон",
        ["ванадзоре"] = "Ванадзор", ["тбилиси"] = "Тбилиси", ["батуми"] = "Батуми"
    };

    public static WeatherQuery? ParseWeather(string request, string? previousCity, DateOnly today)
    {
        Match day = WeatherDay.Match(request);
        bool isWeather = Regex.IsMatch(request, @"\b(?:погод\w*|прогноз погоды)\b");
        bool followUp = previousCity != null && day.Success &&
                        Regex.IsMatch(request, @"^(?:а )?(?:в )?" + Regex.Escape(day.Groups["day"].Value) + "$");
        if (!isWeather && !followUp)
            return null;

        string locationText = Regex.Replace(WeatherDay.Replace(request, ""), @"\bна\s*$", "").Trim();
        Match cityMatch = Regex.Match(locationText, @"\b(?:в|во|для|по)\s+([\p{L}][\p{L} \-]{0,60})");
        string city = cityMatch.Success
            ? Regex.Split(cityMatch.Groups[1].Value, @"\b(?:погода|погоду|прогноз)\b")[0].Trim()
            : previousCity ?? "Ереван";
        if (city.Length == 0)
            city = previousCity ?? "Ереван";
        if (CityForms.TryGetValue(city, out string? cityForm))
            city = cityForm;

        string dayText = day.Groups["day"].Value;
        DayOfWeek? weekday = Weekdays.TryGetValue(dayText, out var value) ? value : null;
        DateOnly? date = null;
        bool hasDate = Regex.IsMatch(dayText, @"^[0-9]");
        if (hasDate)
        {
            string dated = dayText.Count(c => c == '.') == 1 ? $"{dayText}.{today.Year}" : dayText;
            if (DateOnly.TryParseExact(dated, "d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                date = parsed;
        }
        int? days = dayText switch { "вчера" => -1, "сегодня" => 0, "завтра" => 1, "послезавтра" => 2, _ => null };
        return new(city, days, weekday, date, hasDate && date == null);
    }

    public static async Task<(string Reply, AnswerSource? Source)> GetWeatherAsync(WeatherQuery query, CancellationToken cancellationToken)
    {
        if (query.InvalidDate)
            return ("Проверьте дату. Можно сказать «завтра» или указать дату в формате день.месяц.", null);

        string geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(query.City)}&count=6&language=ru";
        using var geocode = await GetJsonAsync(geoUrl, cancellationToken);
        if (!geocode.RootElement.TryGetProperty("results", out var places) || places.GetArrayLength() == 0)
            return ($"Город «{query.City}» не найден. Попробуйте назвать его в именительном падеже.", null);

        var place = places.EnumerateArray().FirstOrDefault(x =>
            string.Equals(x.GetProperty("name").GetString(), query.City, StringComparison.OrdinalIgnoreCase));
        if (place.ValueKind == JsonValueKind.Undefined)
            place = places[0];

        double lat = place.GetProperty("latitude").GetDouble();
        double lon = place.GetProperty("longitude").GetDouble();
        string name = place.GetProperty("name").GetString() ?? query.City;
        if (place.TryGetProperty("country", out var country))
            name += $", {country.GetString()}";
        string url = FormattableString.Invariant(
            $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min,weather_code&timezone=auto&forecast_days=14");
        using var forecast = await GetJsonAsync(url, cancellationToken);
        var source = new AnswerSource("Данные Open-Meteo", url, "");
        var data = forecast.RootElement;
        if (query.DaysAhead == null && query.Weekday == null && query.Date == null)
        {
            var current = data.GetProperty("current");
            return ($"{name}. Сейчас {Degrees(current.GetProperty("temperature_2m"))}, {Condition(current.GetProperty("weather_code").GetInt32())}.", source);
        }

        var daily = data.GetProperty("daily");
        var dates = daily.GetProperty("time");
        var today = DateOnly.ParseExact(dates[0].GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var day = query.Date ?? today.AddDays(query.DaysAhead ??
            (((int)query.Weekday.GetValueOrDefault() - (int)today.DayOfWeek + 7) % 7));
        int index = day.DayNumber - today.DayNumber;
        if (index < 0 || index >= dates.GetArrayLength())
            return ("Прогноз доступен на ближайшие четырнадцать дней, начиная с сегодняшнего.", null);

        string date = day.ToString("dddd, d MMMM", Russian);
        var low = daily.GetProperty("temperature_2m_min")[index];
        var high = daily.GetProperty("temperature_2m_max")[index];
        int code = daily.GetProperty("weather_code")[index].GetInt32();
        return ($"{name}. В прогнозе на {date} от {Degrees(low)} до {Degrees(high)}, {Condition(code)}.", source);
    }

    private static string Degrees(JsonElement value) => $"{value.GetDouble().ToString("0.#", Russian)} °C";
    private static string Condition(int code) => code switch
    {
        0 => "ясно", 1 or 2 => "переменная облачность", 3 => "пасмурно", 45 or 48 => "туман",
        >= 51 and <= 57 => "морось", >= 61 and <= 67 => "дождь", >= 71 and <= 77 => "снег",
        >= 80 and <= 82 => "ливень", 85 or 86 => "снегопад", >= 95 and <= 99 => "гроза", _ => "без описания осадков"
    };

    public static async Task<IReadOnlyList<AnswerSource>> SearchWebAsync(string query, CancellationToken cancellationToken)
    {
        var items = new List<AnswerSource>();
        string encoded = Uri.EscapeDataString(query);
        string? braveKey = Environment.GetEnvironmentVariable("JARVISHUD_BRAVE_SEARCH_KEY");
        if (!string.IsNullOrWhiteSpace(braveKey))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.search.brave.com/res/v1/web/search?q={encoded}&count=5&safesearch=strict");
            request.Headers.Add("X-Subscription-Token", braveKey);
            using var response = await Http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            if (document.RootElement.TryGetProperty("web", out var web) && web.TryGetProperty("results", out var results))
            {
                foreach (var item in results.EnumerateArray())
                {
                    string? url = item.GetProperty("url").GetString();
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                        items.Add(new(Clean(item.GetProperty("title").GetString()), uri.AbsoluteUri,
                            Clean(item.GetProperty("description").GetString())));
                }
            }
            return items;
        }

        string wiki = "https://ru.wikipedia.org";
        string endpoint = $"{wiki}/w/api.php?action=query&list=search&format=json&utf8=1&srlimit=5&srsearch={encoded}";
        using var result = await GetJsonAsync(endpoint, cancellationToken);
        foreach (var page in result.RootElement.GetProperty("query").GetProperty("search").EnumerateArray())
        {
            string title = Clean(page.GetProperty("title").GetString());
            items.Add(new(title, $"{wiki}/?curid={page.GetProperty("pageid").GetInt32()}",
                Clean(page.GetProperty("snippet").GetString())));
        }
        return items;
    }

    public static IReadOnlyList<AnswerSource> SearchFiles(string root, string query, CancellationToken cancellationToken)
    {
        string[] terms = Regex.Matches(query.ToLowerInvariant(), @"[\p{L}0-9_]{3,}")
            .Select(match => match.Value)
            .Where(term => term is not ("где" or "как" or "что" or "файл" or "находится" or "найди" or "покажи"
                or "моем" or "моём" or "проекте" or "проект" or "настраивается"))
            .SelectMany(term => term switch
            {
                "микрофон" or "микрофона" => new[] { "mic", "microphone", "микрофон" },
                "погода" or "погоды" => new[] { "weather", "погод" },
                "таймер" or "таймеры" => new[] { "timer", "таймер" },
                "распознавание" or "распознавания" => new[] { "transcribe", "whisper", "распознав" },
                _ => new[] { term }
            })
            .Distinct().Take(12).ToArray();
        if (terms.Length == 0)
            return [];

        var files = Directory.EnumerateFiles(root, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 7,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System
        });
        var matches = new PriorityQueue<AnswerSource, int>();
        foreach (string file in files.Take(2000))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relative = Path.GetRelativePath(root, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(x => x.StartsWith('.') ||
                x is "bin" or "obj" or "node_modules" or "vendor" or "dist"))
                continue;
            if (Path.GetExtension(file).ToLowerInvariant() is not
                (".cs" or ".axaml" or ".xml" or ".md" or ".txt" or ".py" or ".js" or ".ts" or ".json" or ".css" or ".html" or ".sh"))
                continue;

            try
            {
                if (new FileInfo(file).Length > 196608)
                    continue;
                int titleScore = terms.Count(term => relative.Contains(term, StringComparison.OrdinalIgnoreCase));
                int lineNumber = 0;
                foreach (string line in File.ReadLines(file).Take(1000))
                {
                    lineNumber++;
                    int hits = terms.Count(term => line.Contains(term, StringComparison.OrdinalIgnoreCase));
                    if (hits == 0 && (lineNumber != 1 || titleScore == 0))
                        continue;
                    string text = line.Trim();
                    int score = hits * 3 + titleScore;
                    if (matches.Count == 5 && matches.TryPeek(out _, out int lowest) && score <= lowest)
                        continue;
                    matches.Enqueue(new($"{relative}:{lineNumber}", file, text[..Math.Min(text.Length, 200)]), score);
                    if (matches.Count > 5)
                        matches.Dequeue();
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return matches.UnorderedItems.OrderByDescending(x => x.Priority).Select(match => match.Element).ToArray();
    }

    private static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await Http.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
    }

    private static string Clean(string? html)
    {
        string text = WebUtility.HtmlDecode(Regex.Replace(html ?? "", "<[^>]*>", "")).Trim();
        return text[..Math.Min(text.Length, 450)];
    }
}
