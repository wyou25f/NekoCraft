using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class MicrosoftAuthException : Exception
{
    public MicrosoftAuthException(string message) : base(message) { }
    public MicrosoftAuthException(string message, Exception inner) : base(message, inner) { }
}

public sealed record MicrosoftDeviceCode(
    string DeviceCode,
    string UserCode,
    string VerificationUri,
    string? VerificationUriComplete,
    int ExpiresInSeconds,
    int IntervalSeconds,
    string Message);

public sealed record MicrosoftSession(
    string MinecraftAccessToken,
    string RefreshToken,
    DateTime ExpiresUtc,
    string Uuid,
    string Name,
    string? Xuid);

/// <summary>
/// Вход через Microsoft: device code → Xbox Live → XSTS → Minecraft.
/// Client ID задаётся в настройках лаунчера; секрет клиента не нужен (публичный клиент).
/// </summary>
public sealed class MicrosoftAuthService
{
    private const string DeviceCodeUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
    private const string TokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
    private const string Scope = "XboxLive.signin offline_access";

    public async Task<MicrosoftDeviceCode> StartDeviceCodeAsync(string clientId, CancellationToken ct = default)
    {
        clientId = (clientId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clientId))
            throw new MicrosoftAuthException("Укажите Client ID приложения Microsoft в настройках лаунчера.");

        using var timeout = Net.Timeout(TimeSpan.FromSeconds(25), ct);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scope"] = Scope
        });
        using var response = await Net.Client.PostAsync(DeviceCodeUrl, content, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new MicrosoftAuthException(ReadOAuthError(body) ?? $"Microsoft вернул ошибку {(int)response.StatusCode}. Проверьте Client ID.");

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            return new MicrosoftDeviceCode(
                root.GetProperty("device_code").GetString()!,
                root.GetProperty("user_code").GetString()!,
                root.TryGetProperty("verification_uri", out var uri) ? uri.GetString()! : "https://microsoft.com/link",
                root.TryGetProperty("verification_uri_complete", out var complete) ? complete.GetString() : null,
                root.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 900,
                Math.Max(5, root.TryGetProperty("interval", out var interval) ? interval.GetInt32() : 5),
                root.TryGetProperty("message", out var message) ? message.GetString() ?? string.Empty : string.Empty);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new MicrosoftAuthException("Microsoft вернул неожиданный ответ при запросе кода входа.", ex);
        }
    }

    /// <summary>Ждёт, пока пользователь введёт код на сайте Microsoft, и возвращает сессию Minecraft.</summary>
    public async Task<MicrosoftSession> PollAsync(string clientId, MicrosoftDeviceCode code, Action<string>? status, CancellationToken ct = default)
    {
        var interval = Math.Max(5, code.IntervalSeconds);
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(60, code.ExpiresInSeconds));
        MicrosoftTokenSet tokens;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (DateTime.UtcNow > deadline)
                throw new MicrosoftAuthException("Код входа истёк. Начните вход заново.");
            status?.Invoke("Ожидаем подтверждение на сайте Microsoft…");
            await Task.Delay(TimeSpan.FromSeconds(interval), ct);

            using var timeout = Net.Timeout(TimeSpan.FromSeconds(25), ct);
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["client_id"] = clientId,
                ["device_code"] = code.DeviceCode
            });
            using var response = await Net.Client.PostAsync(TokenUrl, content, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (response.IsSuccessStatusCode)
            {
                tokens = ParseTokenSet(body);
                break;
            }

            var error = ReadOAuthErrorCode(body);
            switch (error)
            {
                case "authorization_pending":
                    continue;
                case "slow_down":
                    interval += 5;
                    continue;
                case "expired_token":
                    throw new MicrosoftAuthException("Код входа истёк. Начните вход заново.");
                case "authorization_declined":
                case "access_denied":
                    throw new MicrosoftAuthException("Вход отклонён на стороне Microsoft.");
                case "bad_verification_code":
                    throw new MicrosoftAuthException("Microsoft не принял код устройства. Начните вход заново.");
                default:
                    throw new MicrosoftAuthException(ReadOAuthError(body) ?? $"Microsoft отклонил вход ({(int)response.StatusCode}).");
            }
        }

        status?.Invoke("Входим в Xbox Live…");
        var session = await CompleteSignInAsync(clientId, tokens, ct);
        status?.Invoke("Готово");
        return session;
    }

    public async Task<MicrosoftSession> RefreshAsync(string clientId, string refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new MicrosoftAuthException("Нет refresh-токена — войдите через Microsoft заново.");
        using var timeout = Net.Timeout(TimeSpan.FromSeconds(30), ct);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = clientId,
            ["refresh_token"] = refreshToken,
            ["scope"] = Scope
        });
        using var response = await Net.Client.PostAsync(TokenUrl, content, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            var message = ReadOAuthError(body) ?? $"Не удалось обновить токен Microsoft ({(int)response.StatusCode}).";
            throw new MicrosoftAuthException(message + " Войдите через Microsoft заново.");
        }
        var tokens = ParseTokenSet(body);
        // Microsoft может не прислать новый refresh_token — тогда оставляем старый.
        if (string.IsNullOrWhiteSpace(tokens.RefreshToken)) tokens = tokens with { RefreshToken = refreshToken };
        return await CompleteSignInAsync(clientId, tokens, ct);
    }

    private sealed record MicrosoftTokenSet(string AccessToken, string RefreshToken, int ExpiresInSeconds);

    private static MicrosoftTokenSet ParseTokenSet(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            return new MicrosoftTokenSet(
                root.GetProperty("access_token").GetString()!,
                root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? string.Empty : string.Empty,
                root.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 3600);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new MicrosoftAuthException("Microsoft вернул неожиданный ответ с токенами.", ex);
        }
    }

    private async Task<MicrosoftSession> CompleteSignInAsync(string clientId, MicrosoftTokenSet tokens, CancellationToken ct)
    {
        var xbox = await XboxLiveAuthenticateAsync(tokens.AccessToken, ct);
        var xsts = await XstsAuthorizeAsync(xbox.Token, ct);
        var mc = await MinecraftLoginAsync(xsts.Token, xsts.UserHash, ct);
        var profile = await GetMinecraftProfileAsync(mc.AccessToken, ct);
        var expires = DateTime.UtcNow.AddSeconds(Math.Max(60, mc.ExpiresInSeconds));
        if (string.IsNullOrWhiteSpace(profile.Id) || string.IsNullOrWhiteSpace(profile.Name))
            throw new MicrosoftAuthException("У аккаунта Microsoft нет профиля Minecraft. Проверьте, что игра куплена на этот аккаунт.");

        _ = clientId;
        return new MicrosoftSession(mc.AccessToken, tokens.RefreshToken, expires, profile.Id, profile.Name, xsts.Xuid ?? xbox.Xuid);
    }

    private sealed record XboxToken(string Token, string UserHash, string? Xuid);

    private static async Task<XboxToken> XboxLiveAuthenticateAsync(string msAccessToken, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["Properties"] = new JsonObject
            {
                ["AuthMethod"] = "RPS",
                ["SiteName"] = "user.auth.xboxlive.com",
                ["RpsTicket"] = "d=" + msAccessToken
            },
            ["RelyingParty"] = "http://auth.xboxlive.com",
            ["TokenType"] = "JWT"
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://user.auth.xboxlive.com/user/authenticate")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.TryAddWithoutValidation("x-xbl-contract-version", "1");
        using var timeout = Net.Timeout(TimeSpan.FromSeconds(30), ct);
        using var response = await Net.Client.SendAsync(request, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new MicrosoftAuthException("Xbox Live отклонил вход. Попробуйте войти заново.");
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var token = root.GetProperty("Token").GetString()!;
            string? uhs = null;
            string? xuid = null;
            if (root.TryGetProperty("DisplayClaims", out var claims) &&
                claims.TryGetProperty("xui", out var xui) && xui.GetArrayLength() > 0)
            {
                var first = xui[0];
                if (first.TryGetProperty("uhs", out var u)) uhs = u.GetString();
                if (first.TryGetProperty("xid", out var x)) xuid = x.GetString();
            }
            if (string.IsNullOrWhiteSpace(uhs))
                throw new MicrosoftAuthException("Xbox Live не вернул идентификатор пользователя.");
            return new XboxToken(token, uhs!, xuid);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new MicrosoftAuthException("Xbox Live вернул неожиданный ответ.", ex);
        }
    }

    private static async Task<XboxToken> XstsAuthorizeAsync(string xblToken, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["Properties"] = new JsonObject
            {
                ["SandboxId"] = "RETAIL",
                ["UserTokens"] = new JsonArray(xblToken)
            },
            ["RelyingParty"] = "rp://api.minecraftservices.com/",
            ["TokenType"] = "JWT"
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://xsts.auth.xboxlive.com/xsts/authorize")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.TryAddWithoutValidation("x-xbl-contract-version", "1");
        using var timeout = Net.Timeout(TimeSpan.FromSeconds(30), ct);
        using var response = await Net.Client.SendAsync(request, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            throw new MicrosoftAuthException(ReadXstsError(body) ?? "XSTS отклонил авторизацию Xbox Live.");
        }
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var token = root.GetProperty("Token").GetString()!;
            string uhs = string.Empty;
            string? xuid = null;
            if (root.TryGetProperty("DisplayClaims", out var claims) &&
                claims.TryGetProperty("xui", out var xui) && xui.GetArrayLength() > 0)
            {
                var first = xui[0];
                if (first.TryGetProperty("uhs", out var u)) uhs = u.GetString() ?? string.Empty;
                if (first.TryGetProperty("xid", out var x)) xuid = x.GetString();
            }
            return new XboxToken(token, uhs, xuid);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new MicrosoftAuthException("XSTS вернул неожиданный ответ.", ex);
        }
    }

    private sealed record MinecraftToken(string AccessToken, int ExpiresInSeconds);

    private static async Task<MinecraftToken> MinecraftLoginAsync(string xstsToken, string userHash, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["identityToken"] = $"XBL3.0 x={userHash};{xstsToken}"
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.minecraftservices.com/authentication/login_with_xbox")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        using var timeout = Net.Timeout(TimeSpan.FromSeconds(30), ct);
        using var response = await Net.Client.SendAsync(request, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new MicrosoftAuthException("Minecraft отклонил вход Xbox Live. Попробуйте позже.");
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            return new MinecraftToken(
                root.GetProperty("access_token").GetString()!,
                root.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 86400);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new MicrosoftAuthException("Minecraft вернул неожиданный ответ при входе.", ex);
        }
    }

    public static async Task<MinecraftProfile> GetMinecraftProfileAsync(string accessToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            throw new MicrosoftAuthException("Нет токена Minecraft — войдите через Microsoft заново.");
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var timeout = Net.Timeout(TimeSpan.FromSeconds(30), ct);
        using var response = await Net.Client.SendAsync(request, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new MicrosoftAuthException("У этого аккаунта Microsoft нет профиля Minecraft (игра не куплена на него).");
        if (!response.IsSuccessStatusCode)
            throw new MicrosoftAuthException($"Профиль Minecraft недоступен ({(int)response.StatusCode}). Войдите заново.");
        try
        {
            return JsonSerializer.Deserialize<MinecraftProfile>(body, JsonFile.Options) ?? new MinecraftProfile();
        }
        catch (JsonException ex)
        {
            throw new MicrosoftAuthException("Minecraft вернул неожиданный профиль.", ex);
        }
    }

    private static string? ReadOAuthErrorCode(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
        }
        catch { return null; }
    }

    private static string? ReadOAuthError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error_codes", out var codes) && codes.ValueKind == JsonValueKind.Array)
                return "Код ошибки Microsoft: " + string.Join(", ", codes.EnumerateArray().Select(c => c.ToString()));
            if (root.TryGetProperty("error_description", out var desc))
                return desc.GetString();
            if (root.TryGetProperty("error", out var error))
                return error.GetString();
            return null;
        }
        catch { return null; }
    }

    private static string? ReadXstsError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("XErr", out var xerr)) return null;
            var code = xerr.ToString();
            return code switch
            {
                "2148916233" => "У этого аккаунта Microsoft нет Xbox-профиля. Создайте его на xbox.com, затем повторите вход.",
                "2148916235" => "Xbox Live недоступен в регионе аккаунта. Смените регион в настройках Microsoft.",
                "2148916236" => "Нужна проверка совершеннолетия (взрослый аккаунт).",
                "2148916237" => "Нужна проверка совершеннолетия (взрослый аккаунт).",
                "2148916238" => "Детский аккаунт нужно добавить в семейную группу Microsoft, чтобы играть.",
                _ => $"Xbox Live отклонил вход (код {code})."
            };
        }
        catch { return null; }
    }
}
