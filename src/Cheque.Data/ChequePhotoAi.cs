using System.Data;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Cheque.Core;
using Cheque.Security;
using Dapper;

namespace Cheque.Data;

// Reads a photo of a hand-written cheque with an AI service online: Claude (Anthropic), OpenAI or Google Gemini,
// whichever the API key belongs to. Used only when the Admin turned it on in Settings and gave a key. The photo is sent to the
// service; nothing else is.
public static class ChequePhotoAi
{
    public const string AnthropicModel = "claude-sonnet-5-5";
    public const string OpenAiModel = "gpt-6.1-terra";
    public const string GeminiModel = "gemini-3.8-flash";
    private const string AnthropicAddress = "https://api.anthropic.com/v1/messages";
    private const string OpenAiAddress = "https://api.openai.com/v1/chat/completions";
    // Google's own Gemini address: works with both kinds of Gemini key (the newer "AQ." auth keys and older "AIza" keys)
    private const string GeminiAddress = "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent";

    // Anthropic keys start with "sk-ant-", OpenAI keys with "sk-" (often "sk-proj-"), Google Gemini keys with "AQ."
    // (new auth keys) or "AIza" (older standard keys)
    public static bool IsAnthropicKey(string key) => key.TrimStart().StartsWith("sk-ant-", StringComparison.Ordinal);
    public static bool IsGeminiKey(string key)
    {
        var k = key.TrimStart();
        return k.StartsWith("AQ.", StringComparison.Ordinal) || k.StartsWith("AIza", StringComparison.Ordinal);
    }
    public static bool LooksLikeKey(string key) => key.StartsWith("sk-", StringComparison.Ordinal) || IsGeminiKey(key);

    public static string ProviderName(string key)
        => IsAnthropicKey(key) ? "Claude (Anthropic)" : IsGeminiKey(key) ? "Google Gemini" : "OpenAI";

    public static string DefaultModel(string key)
        => IsAnthropicKey(key) ? AnthropicModel : IsGeminiKey(key) ? GeminiModel : OpenAiModel;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    private const string Question =
        "This is a photo of a bank cheque (Sri Lanka) that was filled in by hand. Read it and answer with only a JSON object, " +
        "no other words: {\"number\": the 6-digit cheque number printed on the leaf (in a top corner, and at the start of the " +
        "MICR line at the bottom), \"payee\": the name written after \"Pay\", \"amount\": the amount in figures as a plain number " +
        "like 1250.50, \"date\": the cheque date as yyyy-MM-dd}. Use null for anything you cannot read clearly.";

    public static async Task<ChequeReading> ReadAsync(string apiKey, byte[] image, string mediaType, string? model = null,
                                                      CancellationToken cancel = default)
    {
        apiKey = apiKey.Trim();
        model = string.IsNullOrWhiteSpace(model) ? DefaultModel(apiKey) : model.Trim();
        HttpRequestMessage NewRequest() => IsAnthropicKey(apiKey) ? AnthropicRequest(apiKey, model, image, mediaType)
                                         : IsGeminiKey(apiKey) ? GeminiRequest(apiKey, model, image, mediaType)
                                         : OpenAiRequest(apiKey, model, image, mediaType);

        // A busy service (500, 502, 503, 504, 529) usually answers a few seconds later: try up to 3 times
        var waits = new[] { 0, 3, 8 };
        HttpResponseMessage? response = null;
        for (var attempt = 0; attempt < waits.Length; attempt++)
        {
            if (waits[attempt] > 0) await Task.Delay(TimeSpan.FromSeconds(waits[attempt]), cancel);
            response?.Dispose();
            using var request = NewRequest();
            try { response = await Http.SendAsync(request, cancel); }
            catch (HttpRequestException) { throw new InvalidOperationException("Could not reach the AI service. Check the internet connection."); }
            catch (TaskCanceledException) { throw new InvalidOperationException("The AI service took too long to answer. Try again."); }
            if ((int)response.StatusCode is not (500 or 502 or 503 or 504 or 529)) break;
        }

        using (response!)
        {
            var text = await response!.Content.ReadAsStringAsync(cancel);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException((int)response.StatusCode switch
                {
                    500 or 502 or 503 or 504 or 529 =>
                        $"The AI service is overloaded right now ({(int)response.StatusCode}); the key itself is fine. " +
                        "Try again in a minute. If it keeps happening, type another model in the Model box (a \"Flash-Lite\" model is usually less busy).",
                    400 when IsGeminiKey(apiKey) && text.Contains("API_KEY_INVALID") => "The AI service refused the API key. The Admin can check it in Settings.",
                    401 or 403 => "The AI service refused the API key. The Admin can check it in Settings.",
                    429 => "The AI service is busy, or the account has no credits left (add credits on the provider's billing page). Try again later.",
                    404 => "The AI service does not know the model name. The Admin can clear the Model box in Settings to use the usual one.",
                    _ => $"The AI service could not read the photo ({(int)response.StatusCode})."
                });
            using var doc = JsonDocument.Parse(text);
            return ParseAnswer(AnswerText(doc.RootElement));
        }
    }

    // A tiny white picture: enough to check that the key, the model and the internet all work, at almost no cost
    private const string TestPicture = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    /// <summary>Sends one tiny test picture. Returns what to tell the Admin; throws with the reason when it fails.</summary>
    public static async Task<string> TestAsync(string apiKey, string? model, CancellationToken cancel = default)
    {
        apiKey = apiKey.Trim();
        var used = string.IsNullOrWhiteSpace(model) ? DefaultModel(apiKey) : model.Trim();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await ReadAsync(apiKey, Convert.FromBase64String(TestPicture), "image/png", used, cancel);
        return $"Working: {ProviderName(apiKey)} answered in {clock.Elapsed.TotalSeconds:0.0} seconds (model {used}).";
    }

    // The words of the answer: Anthropic puts them in content[].text, OpenAI in choices[0].message.content,
    // Gemini in candidates[0].content.parts[].text
    private static string AnswerText(JsonElement root)
    {
        if (root.TryGetProperty("candidates", out var candidates) && candidates.ValueKind == JsonValueKind.Array
            && candidates.GetArrayLength() > 0 && candidates[0].TryGetProperty("content", out var said)
            && said.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
            return string.Concat(parts.EnumerateArray()
                                      .Where(p => p.TryGetProperty("text", out _) && !(p.TryGetProperty("thought", out var t) && t.ValueKind == JsonValueKind.True))
                                      .Select(p => p.GetProperty("text").GetString()));
        if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            return content.EnumerateArray()
                          .Where(c => c.TryGetProperty("type", out var t) && t.GetString() == "text")
                          .Select(c => c.GetProperty("text").GetString())
                          .FirstOrDefault() ?? "";
        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0
            && choices[0].TryGetProperty("message", out var message) && message.TryGetProperty("content", out var words))
            return words.ValueKind == JsonValueKind.String ? words.GetString() ?? "" : "";
        return "";
    }

    private static HttpRequestMessage AnthropicRequest(string apiKey, string model, byte[] image, string mediaType)
    {
        var body = new
        {
            model,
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

        var request = new HttpRequestMessage(HttpMethod.Post, AnthropicAddress)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    // Gemini: Google's own way of asking (the photo inline), answer as JSON
    private static HttpRequestMessage GeminiRequest(string apiKey, string model, byte[] image, string mediaType)
    {
        var body = new
        {
            contents = new object[]
            {
                new
                {
                    role = "user",
                    parts = new object[]
                    {
                        new { inline_data = new { mime_type = mediaType, data = Convert.ToBase64String(image) } },
                        new { text = Question }
                    }
                }
            },
            generationConfig = new { responseMimeType = "application/json" }
        };
        var address = string.Format(GeminiAddress, Uri.EscapeDataString(model));
        var request = new HttpRequestMessage(HttpMethod.Post, address)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-goog-api-key", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private static HttpRequestMessage OpenAiRequest(string apiKey, string model, byte[] image, string mediaType)
    {
        var body = new
        {
            model,
            max_completion_tokens = 2000,
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = Question },
                        new { type = "image_url", image_url = new { url = $"data:{mediaType};base64,{Convert.ToBase64String(image)}" } }
                    }
                }
            }
        };
        var request = new HttpRequestMessage(HttpMethod.Post, OpenAiAddress)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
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
    public const string ModelSetting = "ai.model";
    public const string ProviderSetting = "ai.provider";      // which service the saved key is for (shown in Settings)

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

    // The model name the Admin typed (null = the usual one for the key's service), and that service's name
    public (string? Model, string? Provider) Details()
    {
        using var conn = _open();
        var model = Get(conn, ModelSetting);
        return (string.IsNullOrWhiteSpace(model) ? null : model, Get(conn, ProviderSetting));
    }

    // The saved key, whether reading is on or off (for "Test AI")
    public string? StoredKey()
    {
        using var conn = _open();
        var stored = Get(conn, KeySetting);
        if (string.IsNullOrEmpty(stored) || _cipher == null) return null;
        try { return _cipher.Unprotect(stored); }
        catch { return null; }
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

    // newKey empty = keep the key already saved; model empty = the usual model for the key's service
    public void Save(bool on, string? newKey, string? model = null)
    {
        newKey = string.IsNullOrWhiteSpace(newKey) ? null : newKey.Trim();
        model = string.IsNullOrWhiteSpace(model) ? "" : model.Trim();
        if (newKey != null && !ChequePhotoAi.LooksLikeKey(newKey))
            throw new InvalidOperationException("That does not look like an API key. Google Gemini keys start with AQ. (or AIza), OpenAI keys with sk-, Anthropic keys with sk-ant-.");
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
            Put(ProviderSetting, ChequePhotoAi.ProviderName(newKey));
        }
        Put(OnSetting, on ? "1" : "0");
        Put(ModelSetting, model);
        var provider = newKey != null ? ChequePhotoAi.ProviderName(newKey)
            : conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = @key", new { key = ProviderSetting }, tx) ?? "AI";
        new AuditWriter(conn).Write(_user, on ? "AI_READING_ON" : "AI_READING_OFF",
            on ? $"cheque photos are read by {provider} online" + (model.Length > 0 ? $" (model {model})" : "") +
                 (newKey != null ? " (new API key)" : "")
               : "cheque photos are not sent online", tx);
        tx.Commit();
    }
}
