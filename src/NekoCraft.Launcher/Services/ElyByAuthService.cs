using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace NekoCraft.Launcher.Services;

public sealed class ElyByAuthException : Exception
{
    public ElyByAuthException(string message) : base(message) { }
    public ElyByAuthException(string message, Exception inner) : base(message, inner) { }
}

public sealed record ElyBySession(string AccessToken, string ClientToken, string Uuid, string Name);

/// <summary>Авторизация Ely.by через Yggdrasil-совместимый authserver (authserver.ely.by/auth/*).</summary>
public sealed class ElyByAuthService
{
    private const string AuthRoot = "https://authserver.ely.by/auth/";

    public Task<ElyBySession> AuthenticateAsync(string login, string password, CancellationToken ct = default)
    {
        login = (login ?? string.Empty).Trim();
        if (login.Length == 0) throw new ElyByAuthException("Введите email или ник Ely.by.");
        if (string.IsNullOrEmpty(password)) throw new ElyByAuthException("Введите пароль Ely.by.");
        return SendAuthAsync("authenticate", new Dictionary<string, object?>
        {
            ["username"] = login,
            ["password"] = password,
            ["clientToken"] = Guid.NewGuid().ToString("N"),
            ["requestUser"] = true
        }, ct);
    }

    public Task<ElyBySession> RefreshAsync(string accessToken, string clientToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken) || string.IsNullOrWhiteSpace(clientToken))
            throw new ElyByAuthException("Сессия Ely.by истекла. Войдите через Ely.by заново.");
        return SendAuthAsync("refresh", new Dictionary<string, object?>
        {
            ["accessToken"] = accessToken,
            ["clientToken"] = clientToken,
            ["requestUser"] = true
        }, ct);
    }

    public async Task ValidateAsync(string accessToken, string clientToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken)) return;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(new { accessToken, clientToken }),
                Encoding.UTF8, "application/json");
            using var timeout = Net.Timeout(TimeSpan.FromSeconds(20), ct);
            using var response = await Net.Client.PostAsync(AuthRoot + "validate", content, timeout.Token);
            if (!response.IsSuccessStatusCode) throw new UnauthorizedAccessException();
        }
        catch (UnauthorizedAccessException)
        {
            throw new ElyByAuthException("Сессия Ely.by больше не действует. Войдите через Ely.by заново.");
        }
        catch (ElyByAuthException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ElyByAuthException("Не удалось проверить сессию Ely.by: " + ex.Message, ex);
        }
    }

    public async Task InvalidateAsync(string accessToken, string clientToken, CancellationToken ct = default)
    {
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(new { accessToken, clientToken }),
                Encoding.UTF8, "application/json");
            using var timeout = Net.Timeout(TimeSpan.FromSeconds(12), ct);
            using var response = await Net.Client.PostAsync(AuthRoot + "invalidate", content, timeout.Token);
        }
        catch { /* выход не должен падать из-за сети */ }
    }

    private static async Task<ElyBySession> SendAuthAsync(string method, Dictionary<string, object?> payload, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var timeout = Net.Timeout(TimeSpan.FromSeconds(30), ct);
            using var response = await Net.Client.PostAsync(AuthRoot + method, content, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            JsonDocument? doc = null;
            try { doc = JsonDocument.Parse(body); } catch (JsonException) { }

            if (!response.IsSuccessStatusCode)
                throw new ElyByAuthException(TranslateError(response.StatusCode, doc?.RootElement));

            var root = doc?.RootElement;
            var accessToken = root is { } r && r.TryGetProperty("accessToken", out var at) ? at.GetString() : null;
            var clientToken = root is { } r2 && r2.TryGetProperty("clientToken", out var ctProp) ? ctProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(accessToken))
                throw new ElyByAuthException("Ely.by вернул пустой токен. Попробуйте ещё раз.");

            JsonElement profile = default;
            var hasProfile = root is { } r3 && r3.TryGetProperty("selectedProfile", out profile) &&
                             profile.ValueKind == JsonValueKind.Object;
            var uuid = hasProfile && profile.TryGetProperty("id", out var id) ? id.GetString() ?? string.Empty : string.Empty;
            var name = hasProfile && profile.TryGetProperty("name", out var nm) ? nm.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(uuid) || string.IsNullOrWhiteSpace(name))
                throw new ElyByAuthException("У аккаунта Ely.by нет игрового персонажа. Зайдите на ely.by, создайте профиль и повторите вход.");

            return new ElyBySession(accessToken!, clientToken ?? payload["clientToken"] as string ?? string.Empty,
                uuid.Replace("-", string.Empty).ToLowerInvariant(), name);
        }
        catch (ElyByAuthException) { throw; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ElyByAuthException("Ely.by не ответил вовремя. Проверьте интернет и попробуйте ещё раз.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException)
        {
            throw new ElyByAuthException("Не удалось связаться с Ely.by: " + ex.Message, ex);
        }
    }

    private static string TranslateError(HttpStatusCode status, JsonElement? root)
    {
        var code = string.Empty;
        var message = string.Empty;
        if (root is { ValueKind: JsonValueKind.Object } r)
        {
            if (r.TryGetProperty("error", out var e)) code = e.GetString() ?? string.Empty;
            if (r.TryGetProperty("errorMessage", out var m)) message = m.GetString() ?? string.Empty;
        }

        if (status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized ||
            code.Contains("Forbidden", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Invalid credentials", StringComparison.OrdinalIgnoreCase))
            return "Неверный логин или пароль Ely.by.";
        if (code.Contains("Unregistered", StringComparison.OrdinalIgnoreCase))
            return "Такого аккаунта Ely.by нет. Проверьте логин или зарегистрируйтесь на ely.by.";
        if (code.Contains("TooMany", StringComparison.OrdinalIgnoreCase) || (int)status == 429)
            return "Слишком много попыток входа. Подождите пару минут и повторите.";
        if (!string.IsNullOrWhiteSpace(message)) return "Ely.by: " + message;
        return $"Ely.by отклонил запрос ({(int)status}).";
    }
}
