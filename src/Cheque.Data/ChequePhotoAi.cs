using System.Data;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Cheque.Core;
using Cheque.Security;
using Dapper;

namespace Cheque.Data;

// Reads a photo of a hand-written cheque with an AI service online (Claude, by Anthropic). Used only when the Admin
// turned it on in Settings and gave an API key. The photo is sent to the service; nothing else is.
public static class ChequePhotoAi
{
    public const string Model = "claude-sonnet-5-5";
    private const string Address = "https://api.anthropic.com/v1/messages";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    private const string Question =
        "This is a photo of a bank cheque (Sri Lanka) that was filled in by hand. Read it and answer with only a JSON object, " +
        "no other words: {\"number\": the 6-digit cheque number printed on the leaf (in a top corner, and at the start of the " +
        "MICR line at the bottom), \"payee\": the name written after \"Pay\", \"amount\": the amount in figures as a plain number " +
        "like 1250.50, \"date\": the cheque date as yyyy-MM-dd}. Use null for anything you cannot read clearly.";

    public static async Task<ChequeReading> ReadAsync(string apiKey, byte[] image, string mediaType, CancellationToken cancel = default)
    {
        var body = new
        {
            model = Model,
            max_tokens = 400,
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "image", source = new { type = "base64", media_type = mediaType, data = Convert.ToBase64String(image) } },
                        new { type = "text", text = Question }
                    }
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, Address)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try { response = await Http.SendAsync(request, cancel); }
        catch (HttpRequestException) { throw new InvalidOperationException("Could not reach the AI service. Check the internet connection."); }
        catch (TaskCanceledException) { throw new InvalidOperationException("The AI service took too long to answer. Try again."); }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancel);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException((int)response.StatusCode switch
                {
                    401 or 403 => "The AI service refused the API key. The Admin can check it in Settings.",
                    429 => "The AI service is busy or the account's limit is reached. Try again in a minute.",
                    _ => $"The AI service could not read the photo ({(int)response.StatusCode})."
                });
            using var doc = JsonDocument.Parse(text);
            var answer = doc.RootElement.GetProperty("content").EnumerateArray()
                            .Where(c => c.TryGetProperty("type", out var t) && t.GetString() == "text")
                            .Select(c => c.GetProperty("text").GetString())
                            .FirstOrDefault() ?? "";
            return ParseAnswer(answer);
        }
    }

    // The JSON object in the answer, turned into the cheque's details (anything unclear stays empty)
    public static ChequeReading ParseAnswer(string answer)
    {
        var reading = new ChequeReading();
        var start = answer.IndexOf('{');
        var end = answer.LastIndexOf('}');
        if (start < 0 || end <= start) return reading;

        JsonDocument doc;
        try { doc = JsonDocument.Parse(answer[start..(end + 1)]); }
        catch (JsonException) { return reading; }
        using (doc)
        {
            var root = doc.RootElement;
            string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number
                ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText())?.Trim()
                : null;

            if (Text("number") is { } number)
            {
                var digits = new string(number.Where(char.IsDigit).ToArray());
                if (digits.Length is > 0 and <= 9 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0)
                    reading.Number = n;
            }
            if (Text("payee") is { Length: > 1 } payee) reading.Payee = payee.Replace("*", "").Trim();
            if (Text("amount") is { } amount && Money.TryParseCents(amount, out var cents)) reading.AmountCents = cents;
            if (Text("date") is { } date &&
                DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                reading.Date = d;
        }
        return reading;
    }
}

// The Admin's choice to read cheque photos with AI, and the API key (kept encrypted, like the mail password)
public class PhotoReadingService
{
    public const string OnSetting = "ai.read_cheques";
    public const string KeySetting = "ai.api_key";

    private readonly Func<IDbConnection> _open;
    private readonly string _user;
    private readonly FieldCipher? _cipher;

    public PhotoReadingService(Func<IDbConnection> open, string user, FieldCipher? cipher)
    {
        _open = open;
        _user = user;
        _cipher = cipher;
    }

    private string? Get(IDbConnection conn, string key)
        => conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = @key", new { key });

    public (bool On, bool HasKey) Load()
    {
        using var conn = _open();
        var hasKey = !string.IsNullOrEmpty(Get(conn, KeySetting));
        return (Get(conn, OnSetting) == "1" && hasKey, hasKey);
    }

    // The key to use now, or null when AI reading is off
    public string? ApiKey()
    {
        using var conn = _open();
        if (Get(conn, OnSetting) != "1") return null;
        var stored = Get(conn, KeySetting);
        if (string.IsNullOrEmpty(stored) || _cipher == null) return null;
        try { return _cipher.Unprotect(stored); }
        catch { return null; }
    }

    // newKey empty = keep the key already saved
    public void Save(bool on, string? newKey)
    {
        newKey = string.IsNullOrWhiteSpace(newKey) ? null : newKey.Trim();
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var hasKey = newKey != null || !string.IsNullOrEmpty(conn.ExecuteScalar<string?>(
            "SELECT setting_value FROM app_setting WHERE setting_key = @key", new { key = KeySetting }, tx));
        if (on && !hasKey) throw new InvalidOperationException("Paste the API key first.");

        void Put(string key, string value) => conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES (@key, @value)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
            new { key, value }, tx);

        if (newKey != null)
        {
            if (_cipher == null) throw new InvalidOperationException("Please sign in again.");
            Put(KeySetting, _cipher.Protect(newKey));
        }
        Put(OnSetting, on ? "1" : "0");
        new AuditWriter(conn).Write(_user, on ? "AI_READING_ON" : "AI_READING_OFF",
            on ? "cheque photos are read by AI online" + (newKey != null ? " (new API key)" : "") : "cheque photos are not sent online", tx);
        tx.Commit();
    }
}
