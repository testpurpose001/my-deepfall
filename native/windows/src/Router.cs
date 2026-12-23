// 9router is a local OpenAI-compatible gateway. Its /v1/models reply carries the
// capacities Deepfall needs (vision, tools, context, output cap, thinking levels).
// Only vision-capable, tool-capable models are offered: Deepfall sends screenshots.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Deepfall
{
    public sealed class RouterModel
    {
        public string Id = "";
        public int ContextWindow, MaxTokens;
        public bool Reasoning;
        public string[] ThinkingLevels = new string[0];
        public override string ToString() => Id;
    }

    public static class RouterCatalog
    {
        public const string DefaultUrl = "http://127.0.0.1:20128/v1";
        public const string PreferredModel = "tokenrouter/deepseek/deepseek-v4.1-flash-1214-free";
        static readonly string[] Levels = { "off", "minimal", "low", "medium", "high", "xhigh", "max" };

        /// <summary>Trim a gateway base URL. Returns null unless it is an absolute http(s) URL.</summary>
        public static string? NormalizeUrl(string? value)
        {
            var text = (value ?? "").Trim().TrimEnd('/');
            if (text.Length == 0 || text.Length > 500) return null;
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return null;
            if (uri.UserInfo.Length > 0 || uri.Fragment.Length > 0 || uri.Query.Length > 0) return null;
            return text;
        }

        /// <summary>Read the gateway's OpenAI-style model list and keep models that can see the screen and call tools.</summary>
        public static List<RouterModel> ParseModels(string json, out int total)
        {
            JObject root;
            try { root = JObject.Parse(json); } catch (JsonException e) { throw new FormatException("9router returned invalid JSON.", e); }
            var data = root["data"] as JArray ?? throw new FormatException("9router's reply has no model list.");
            total = data.Count;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var models = new List<RouterModel>();
            foreach (var token in data)
            {
                if (!(token is JObject entry) || !(entry["id"]?.Value<string>() is string id) || id.Length == 0 || id.Length > 300 || !seen.Add(id)) continue;
                var caps = entry["capabilities"] as JObject ?? new JObject();
                if (caps["vision"]?.Value<bool?>() != true || caps["tools"]?.Value<bool?>() != true) continue;
                int Positive(JToken? a, JToken? b, int fallback)
                {
                    foreach (var t in new[] { a, b })
                    {
                        try
                        {
                            var v = t?.Value<long?>();
                            if (v is long n && n > 0 && n <= int.MaxValue) return (int)n;
                        }
                        catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException) { }
                    }
                    return fallback;
                }
                var levels = new List<string>();
                if (entry["thinking_levels"] is JArray arr)
                    foreach (var lv in arr.Select(t => { try { return t.Value<string>(); } catch { return null; } }).Where(t => t != null))
                        if (lv!.Equals("none", StringComparison.OrdinalIgnoreCase)) { if (!levels.Contains("off")) levels.Add("off"); }
                        else if (Levels.Contains(lv!.ToLowerInvariant()) && !levels.Contains(lv.ToLowerInvariant())) levels.Add(lv.ToLowerInvariant());
                models.Add(new RouterModel
                {
                    Id = id,
                    ContextWindow = Positive(caps["contextWindow"], entry["context_length"], 1_000_000),
                    MaxTokens = Positive(caps["maxOutput"], entry["max_completion_tokens"], 128_000),
                    Reasoning = caps["reasoning"]?.Value<bool?>() == true,
                    ThinkingLevels = levels.ToArray(),
                });
            }
            return models;
        }

        /// <summary>The pi-ai model profile stored in deepfall-model.json for the selected gateway model.</summary>
        public static JObject Profile(RouterModel model)
        {
            var efforts = new JObject();
            if (model.Reasoning)
                foreach (var level in Levels)
                    if (model.ThinkingLevels.Contains(level))
                        efforts[level] = level == "off" ? (JToken)JValue.CreateNull() : level;
            var profile = new JObject
            {
                ["id"] = model.Id,
                ["name"] = model.Id,
                ["contextWindow"] = Math.Max(1, model.ContextWindow),
                ["maxTokens"] = Math.Max(1, model.MaxTokens),
                ["input"] = new JArray("text", "image"),
            };
            if (model.Reasoning && efforts.Count > 0) profile["reasoningEfforts"] = efforts;
            else if (!model.Reasoning) profile["reasoningEfforts"] = false;
            return profile;
        }

        /// <summary>Pick the saved model, a sensible DeepSeek Flash default, or the first offered model.</summary>
        public static RouterModel Pick(IReadOnlyList<RouterModel> models, string? current)
        {
            return models.FirstOrDefault(m => m.Id == current)
                ?? models.FirstOrDefault(m => m.Id == PreferredModel)
                ?? models.FirstOrDefault(m => m.Id.Contains("deepseek") && m.Id.Contains("flash"))
                ?? models[0];
        }

        public static string Endpoint(string baseUrl, string path) => baseUrl.TrimEnd('/') + "/" + path.TrimStart('/');

        static HttpClient Client(int seconds)
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(seconds) };
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return client;
        }

        /// <summary>GET /models with the draft (or stored) key. A local 9router lists its models without charging a model call.</summary>
        public static async Task<(List<RouterModel> Models, int Total)> FetchModels(string baseUrl, string? apiKey)
        {
            using var http = Client(25);
            var request = new HttpRequestMessage(HttpMethod.Get, Endpoint(baseUrl, "models"));
            if (!string.IsNullOrEmpty(apiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using var response = await http.SendAsync(request).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException(Describe(response.StatusCode, "list models"));
            var parsed = ParseModels(text, out var total);
            return (parsed, total);
        }

        /// <summary>A one-shot, tiny chat call checks the key and the selected model (9router enforces keys on chat, not /models).</summary>
        public static async Task VerifyChat(string baseUrl, string apiKey, string model)
        {
            using var http = Client(60);
            var payload = new JObject
            {
                ["model"] = model,
                ["messages"] = new JArray(new JObject { ["role"] = "user", ["content"] = "Reply with OK." }),
                ["max_tokens"] = 8,
                ["stream"] = false,
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint(baseUrl, "chat/completions"))
            { Content = new StringContent(payload.ToString(Formatting.None), Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using var response = await http.SendAsync(request).ConfigureAwait(false);
            await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException(Describe(response.StatusCode, "verify the key"));
        }

        static string Describe(HttpStatusCode statusCode, string action)
        {
            var code = (int)statusCode;
            if (statusCode == HttpStatusCode.Unauthorized || statusCode == HttpStatusCode.Forbidden) return "9router rejected this API key. Check the key in the 9router dashboard.";
            if (statusCode == HttpStatusCode.NotFound) return "9router could not find that endpoint or model. Check the gateway URL and choose an offered model.";
            if (code == 402) return "9router accepted the connection, but the selected model has no remaining quota.";
            if (code == 429) return "9router is rate-limiting this model right now. Wait a moment or choose another model.";
            if (code == 400) return "9router refused the request for this model. The model may be unavailable or incompatible.";
            return "9router could not " + action + " (HTTP " + code + " " + statusCode + ").";
        }
    }
}
