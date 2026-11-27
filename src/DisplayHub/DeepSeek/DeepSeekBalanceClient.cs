using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DeepSeekCost;

/// <summary>
/// Official API: GET /user/balance. Only balance is available here; spend has
/// to be inferred from balance changes.
/// </summary>
public sealed class DeepSeekBalanceClient
{
    private readonly HttpClient _http;

    public DeepSeekBalanceClient(HttpClient http)
    {
        _http = http;
        var configuredBase = Environment.GetEnvironmentVariable("DEEPSEEKCOST_API_BASE_URL");
        _http.BaseAddress ??= new Uri(
            string.IsNullOrWhiteSpace(configuredBase)
                ? "https://api.deepseek.com/"
                : configuredBase);
        _http.Timeout = TimeSpan.FromSeconds(20);
    }

    public async Task<BalanceSnapshot> GetAsync(
        string apiKey,
        string currency,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "user/balance");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var body = await response.Content
            .ReadAsStringAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new DeepSeekApiException(
                Describe(response.StatusCode),
                (int)response.StatusCode);
        }

        try
        {
            return BalanceParser.Parse(body, currency, DateTimeOffset.Now);
        }
        catch (JsonException)
        {
            throw new DeepSeekApiException("余额接口返回了无法解析的数据。");
        }
    }

    private static string Describe(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "API Key 无效或已失效。",
        HttpStatusCode.Forbidden => "API Key 没有访问余额的权限。",
        HttpStatusCode.TooManyRequests => "请求过于频繁，请稍后再试。",
        _ when (int)status >= 500 => $"DeepSeek 服务暂时不可用（HTTP {(int)status}）。",
        _ => $"余额接口返回 HTTP {(int)status}。"
    };
}
