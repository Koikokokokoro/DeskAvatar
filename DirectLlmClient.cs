using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DeskAvatar;

/// <summary>
/// Native C# OpenAI-compatible /chat/completions client for Standalone LLM mode.
/// Zero Python server required — keeps lightweight multi-turn memory in RAM.
/// </summary>
public sealed class DirectLlmClient
{
    private readonly List<(string Role, string Content)> _history = new();
    private const int MaxHistoryPairs = 10;

    public void ClearHistory() => _history.Clear();

    public async Task<(string? Reply, string? Error)> ChatAsync(
        LlmProfile profile,
        string userText,
        string systemPrompt)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.BaseUrl) || string.IsNullOrWhiteSpace(profile.Model))
            return (null, "请先在设置 → 模型 API 中配置 Base URL 与模型名称");

        var baseUrl = profile.BaseUrl.Trim().TrimEnd('/');
        var endpoint = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : $"{baseUrl}/chat/completions";

        var messages = new List<object>
        {
            new
            {
                role = "system",
                content = string.IsNullOrWhiteSpace(systemPrompt)
                    ? "你是活泼可爱的桌面宠物，请用简洁自然的简体中文回复（1-3 句话），不要使用 Markdown 格式。"
                    : systemPrompt.Trim()
            }
        };

        foreach (var (role, content) in _history)
            messages.Add(new { role, content });
        messages.Add(new { role = "user", content = userText });

        var payload = new
        {
            model = profile.Model.Trim(),
            messages,
            temperature = 0.75,
            max_tokens = 256
        };

        try
        {
            var isLocal = baseUrl.Contains("127.0.0.1") || baseUrl.Contains("localhost");
            var handler = new HttpClientHandler { UseProxy = !isLocal };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
            if (!string.IsNullOrWhiteSpace(profile.ApiKey))
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey.Trim());

            var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var resp = await client.PostAsync(endpoint, content);
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                return (null, $"HTTP {(int)resp.StatusCode}: {body[..Math.Min(body.Length, 160)]}");

            using var doc = JsonDocument.Parse(body);
            var reply = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString()?.Trim();

            if (string.IsNullOrWhiteSpace(reply))
                return (null, "模型返回空内容");

            _history.Add(("user", userText));
            _history.Add(("assistant", reply));
            while (_history.Count > MaxHistoryPairs * 2)
                _history.RemoveRange(0, 2);

            return (reply, null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }
}
