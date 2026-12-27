using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>Несколько аккаунтов: офлайн-профили и Microsoft-аккаунты с токенами Minecraft.</summary>
public sealed class AccountService
{
    private readonly AppPaths _paths;
    private readonly SettingsService _settings;
    private readonly MicrosoftAuthService _microsoft;
    private readonly ElyByAuthService _elyBy = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ObservableCollection<Account> Accounts { get; } = new();
    public Account? Active { get; private set; }

    public event EventHandler? Changed;

    public AccountService(AppPaths paths, SettingsService settings, MicrosoftAuthService microsoft)
    {
        _paths = paths;
        _settings = settings;
        _microsoft = microsoft;
    }

    public string MicrosoftClientId => (_settings.Current.MicrosoftClientId ?? string.Empty).Trim();

    public async Task LoadAsync()
    {
        _paths.Ensure();
        var state = await JsonFile.ReadAsync<AccountsState>(_paths.AccountsFile) ?? new AccountsState();
        Accounts.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var account in state.Accounts ?? new List<Account>())
        {
            if (account is null) continue;
            if (string.IsNullOrWhiteSpace(account.Id) || !seen.Add(account.Id)) account.Id = Guid.NewGuid().ToString("N");
            account.Name = string.IsNullOrWhiteSpace(account.Name) ? "Steve" : account.Name.Trim();
            if (account.Kind == AccountKind.Offline || string.IsNullOrWhiteSpace(account.Uuid))
                account.Uuid = OfflineUuid(account.Name);
            account.Uuid = account.Uuid.Replace("-", string.Empty).ToLowerInvariant();
            Accounts.Add(account);
        }

        Active = Accounts.FirstOrDefault(a => a.Id == state.ActiveId) ?? Accounts.FirstOrDefault();
        if (Accounts.Count == 0)
        {
            var seed = new Account
            {
                Kind = AccountKind.Offline,
                Name = _settings.SafeNickname(),
                Uuid = OfflineUuid(_settings.SafeNickname())
            };
            Accounts.Add(seed);
            Active = seed;
        }
        Active ??= Accounts[0];
        await ApplyActiveNicknameAsync();
        await SaveCoreAsync(raise: false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task ApplyActiveNicknameAsync()
    {
        if (Active is not { Kind: AccountKind.Offline }) return;
        if (string.Equals(_settings.Current.Nickname, Active.Name, StringComparison.Ordinal)) return;
        _settings.Current.Nickname = Active.Name;
        await _settings.SaveAsync();
    }

    public async Task SetActiveAsync(Account account)
    {
        if (!Accounts.Contains(account)) return;
        Active = account;
        account.LastUsedUtc = DateTime.UtcNow;
        await ApplyActiveNicknameAsync();
        await SaveCoreAsync();
    }

    public async Task<Account> AddOfflineAsync(string nickname)
    {
        var clean = (nickname ?? string.Empty).Trim();
        ValidateNickname(clean);
        if (Accounts.Any(a => string.Equals(a.Name, clean, StringComparison.OrdinalIgnoreCase)))
            throw new MicrosoftAuthException($"Аккаунт с ником «{clean}» уже есть в списке.");

        var account = new Account
        {
            Kind = AccountKind.Offline,
            Name = clean,
            Uuid = OfflineUuid(clean)
        };
        Accounts.Add(account);
        Active = account;
        account.LastUsedUtc = DateTime.UtcNow;
        await ApplyActiveNicknameAsync();
        await SaveCoreAsync();
        return account;
    }

    public async Task RenameOfflineAsync(Account account, string nickname)
    {
        if (account.Kind != AccountKind.Offline) throw new MicrosoftAuthException("Ник Microsoft-аккаунта менять нельзя.");
        var clean = (nickname ?? string.Empty).Trim();
        ValidateNickname(clean);
        if (Accounts.Any(a => !ReferenceEquals(a, account) && string.Equals(a.Name, clean, StringComparison.OrdinalIgnoreCase)))
            throw new MicrosoftAuthException($"Аккаунт с ником «{clean}» уже есть в списке.");
        account.Name = clean;
        account.Uuid = OfflineUuid(clean);
        if (ReferenceEquals(Active, account)) await ApplyActiveNicknameAsync();
        await SaveCoreAsync();
    }

    /// <summary>Если в настройках поменяли ник активного офлайн-профиля — переносим его в аккаунт.</summary>
    public async Task SyncActiveOfflineFromSettingsAsync()
    {
        if (Active is not { Kind: AccountKind.Offline } account) return;
        var clean = (_settings.Current.Nickname ?? string.Empty).Trim();
        if (!ProfileService.IsValidNickname(clean)) return;
        if (string.Equals(account.Name, clean, StringComparison.Ordinal)) return;
        if (Accounts.Any(a => !ReferenceEquals(a, account) && string.Equals(a.Name, clean, StringComparison.OrdinalIgnoreCase)))
        {
            // Ник занят другим аккаунтом — возвращаем в настройки имя активного.
            _settings.Current.Nickname = account.Name;
            await _settings.SaveAsync();
            return;
        }
        account.Name = clean;
        account.Uuid = OfflineUuid(clean);
        await SaveCoreAsync();
    }

    public async Task RemoveAsync(Account account)
    {
        if (!Accounts.Remove(account)) return;
        if (ReferenceEquals(Active, account))
        {
            Active = Accounts.FirstOrDefault();
            if (Active is null)
            {
                var name = _settings.SafeNickname();
                if (Accounts.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))) name = "Player";
                Active = new Account { Kind = AccountKind.Offline, Name = name, Uuid = OfflineUuid(name) };
                Accounts.Add(Active);
            }
        }
        await ApplyActiveNicknameAsync();
        await SaveCoreAsync();
    }

    private static void ValidateNickname(string clean)
    {
        if (!ProfileService.IsValidNickname(clean))
            throw new MicrosoftAuthException("Ник: 3–16 символов, только латиница, цифры и подчёркивание.");
    }

    public async Task<Account> SignInMicrosoftAsync(MicrosoftDeviceCode code, Action<string>? status, CancellationToken ct = default)
    {
        var clientId = MicrosoftClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            throw new MicrosoftAuthException("Укажите Client ID приложения Microsoft в настройках лаунчера.");
        var session = await _microsoft.PollAsync(clientId, code, status, ct);
        var uuid = session.Uuid.Replace("-", string.Empty).ToLowerInvariant();
        var account = Accounts.FirstOrDefault(a => a.Kind == AccountKind.Microsoft &&
                                                   string.Equals(a.Uuid.Replace("-", string.Empty), uuid, StringComparison.OrdinalIgnoreCase));
        if (account is null)
        {
            account = new Account { Kind = AccountKind.Microsoft };
            Accounts.Add(account);
        }
        account.Kind = AccountKind.Microsoft;
        account.Name = session.Name;
        account.Uuid = uuid;
        account.AccessToken = session.MinecraftAccessToken;
        if (!string.IsNullOrWhiteSpace(session.RefreshToken)) account.RefreshToken = session.RefreshToken;
        account.ExpiresUtc = session.ExpiresUtc;
        account.Xuid = session.Xuid;
        account.LastUsedUtc = DateTime.UtcNow;
        Active = account;
        await SaveCoreAsync();
        return account;
    }

    /// <summary>Вход в аккаунт Ely.by по логину/email и паролю (Yggdrasil authserver.ely.by).</summary>
    public async Task<Account> SignInElyByAsync(string login, string password, CancellationToken ct = default)
    {
        var session = await _elyBy.AuthenticateAsync(login, password, ct);
        var uuid = session.Uuid.Replace("-", string.Empty).ToLowerInvariant();
        var account = Accounts.FirstOrDefault(a => a.Kind == AccountKind.ElyBy &&
                                                   string.Equals(a.Uuid.Replace("-", string.Empty), uuid, StringComparison.OrdinalIgnoreCase));
        if (account is null)
        {
            account = new Account { Kind = AccountKind.ElyBy };
            Accounts.Add(account);
        }
        account.Kind = AccountKind.ElyBy;
        account.Name = session.Name;
        account.Uuid = uuid;
        account.AccessToken = session.AccessToken;
        account.RefreshToken = session.ClientToken;
        account.ExpiresUtc = null;
        account.Xuid = null;
        account.LastUsedUtc = DateTime.UtcNow;
        Active = account;
        await ApplyActiveNicknameAsync();
        await SaveCoreAsync();
        return account;
    }

    /// <summary>Обновляет accessToken Ely.by перед запуском игры. Бросает исключение, если сессия истекла.</summary>
    public async Task<string?> EnsureElyByTokenAsync(Account account, bool force = false, CancellationToken ct = default)
    {
        if (account.Kind != AccountKind.ElyBy) return null;
        if (!force && !string.IsNullOrWhiteSpace(account.AccessToken)) return account.AccessToken;
        if (string.IsNullOrWhiteSpace(account.AccessToken) || string.IsNullOrWhiteSpace(account.RefreshToken))
            throw new ElyByAuthException("Сессия Ely.by истекла. Войдите через Ely.by заново на экране «Аккаунты».");
        ElyBySession session;
        try
        {
            session = await _elyBy.RefreshAsync(account.AccessToken, account.RefreshToken, ct);
        }
        catch (ElyByAuthException)
        {
            account.AccessToken = null;
            await SaveCoreAsync();
            throw;
        }
        account.AccessToken = session.AccessToken;
        account.RefreshToken = session.ClientToken;
        account.Name = session.Name;
        account.Uuid = session.Uuid;
        await SaveCoreAsync();
        return account.AccessToken;
    }

    public async Task SignOutElyByAsync(Account account, CancellationToken ct = default)
    {
        if (account.Kind != AccountKind.ElyBy) return;
        if (!string.IsNullOrWhiteSpace(account.AccessToken) && !string.IsNullOrWhiteSpace(account.RefreshToken))
            await _elyBy.InvalidateAsync(account.AccessToken, account.RefreshToken, ct);
        account.AccessToken = null;
        account.RefreshToken = null;
        await SaveCoreAsync();
    }

    /// <summary>Возвращает актуальный токен Minecraft; при необходимости обновляет его через refresh_token.</summary>
    public async Task<string?> EnsureMicrosoftTokenAsync(Account account, bool force = false, CancellationToken ct = default)
    {
        if (account.Kind != AccountKind.Microsoft) return null;
        if (!force && !string.IsNullOrWhiteSpace(account.AccessToken) &&
            account.ExpiresUtc is { } expires && expires > DateTime.UtcNow.AddMinutes(3))
            return account.AccessToken;
        if (string.IsNullOrWhiteSpace(account.RefreshToken))
            throw new MicrosoftAuthException("Сессия Microsoft истекла. Войдите через Microsoft заново.");
        var clientId = MicrosoftClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            throw new MicrosoftAuthException("Укажите Client ID приложения Microsoft в настройках лаунчера.");

        MicrosoftSession session;
        try
        {
            session = await _microsoft.RefreshAsync(clientId, account.RefreshToken, ct);
        }
        catch (MicrosoftAuthException)
        {
            account.AccessToken = null;
            account.ExpiresUtc = null;
            await SaveCoreAsync();
            throw;
        }

        account.AccessToken = session.MinecraftAccessToken;
        if (!string.IsNullOrWhiteSpace(session.RefreshToken)) account.RefreshToken = session.RefreshToken;
        account.ExpiresUtc = session.ExpiresUtc;
        account.Name = session.Name;
        account.Uuid = session.Uuid.Replace("-", string.Empty).ToLowerInvariant();
        account.Xuid = session.Xuid ?? account.Xuid;
        await SaveCoreAsync();
        return account.AccessToken;
    }

    private async Task<T> WithTokenAsync<T>(Account account, Func<string, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        var token = await EnsureMicrosoftTokenAsync(account, false, ct) ?? throw new MicrosoftAuthException("Аккаунт не авторизован.");
        try
        {
            return await action(token, ct);
        }
        catch (UnauthorizedAccessException)
        {
            token = await EnsureMicrosoftTokenAsync(account, true, ct) ?? throw new MicrosoftAuthException("Аккаунт не авторизован.");
            return await action(token, ct);
        }
    }

    public Task<MinecraftProfile> GetMicrosoftProfileAsync(Account account, CancellationToken ct = default)
        => WithTokenAsync(account, (token, innerCt) => MicrosoftAuthService.GetMinecraftProfileAsync(token, innerCt), ct);

    public Task UploadMicrosoftSkinAsync(Account account, byte[] png, bool slim, CancellationToken ct = default)
    {
        if (account.Kind != AccountKind.Microsoft) throw new MicrosoftAuthException("Отправка скина доступна только Microsoft-аккаунту.");
        return WithTokenAsync(account, async (token, innerCt) =>
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(slim ? "slim" : "classic"), "variant");
            var file = new ByteArrayContent(png);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "file", "skin.png");
            await SendMicrosoftAsync(HttpMethod.Post, "https://api.minecraftservices.com/minecraft/profile/skins", token, form, innerCt);
            return true;
        }, ct);
    }

    public Task ResetMicrosoftSkinAsync(Account account, CancellationToken ct = default)
    {
        if (account.Kind != AccountKind.Microsoft) throw new MicrosoftAuthException("Сброс скина доступен только Microsoft-аккаунту.");
        return WithTokenAsync(account, async (token, innerCt) =>
        {
            await SendMicrosoftAsync(HttpMethod.Delete, "https://api.minecraftservices.com/minecraft/profile/skins/active", token, null, innerCt);
            return true;
        }, ct);
    }

    public Task ActivateMicrosoftCapeAsync(Account account, string capeId, CancellationToken ct = default)
    {
        if (account.Kind != AccountKind.Microsoft) throw new MicrosoftAuthException("Плащи доступны только Microsoft-аккаунту.");
        return WithTokenAsync(account, async (token, innerCt) =>
        {
            using var content = new StringContent(JsonSerializer.Serialize(new { capeId }), Encoding.UTF8, "application/json");
            await SendMicrosoftAsync(HttpMethod.Put, "https://api.minecraftservices.com/minecraft/profile/capes/active", token, content, innerCt);
            return true;
        }, ct);
    }

    public Task ResetMicrosoftCapeAsync(Account account, CancellationToken ct = default)
    {
        if (account.Kind != AccountKind.Microsoft) throw new MicrosoftAuthException("Плащи доступны только Microsoft-аккаунту.");
        return WithTokenAsync(account, async (token, innerCt) =>
        {
            await SendMicrosoftAsync(HttpMethod.Delete, "https://api.minecraftservices.com/minecraft/profile/capes/active", token, null, innerCt);
            return true;
        }, ct);
    }

    private static async Task SendMicrosoftAsync(HttpMethod method, string url, string token, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/json");
        using var timeout = Net.Timeout(TimeSpan.FromSeconds(40), ct);
        using var response = await Net.Client.SendAsync(request, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException("Токен Minecraft больше не действует.");
        if (!response.IsSuccessStatusCode)
        {
            var detail = string.Empty;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("errorMessage", out var em)) detail = em.GetString() ?? string.Empty;
                else if (doc.RootElement.TryGetProperty("error", out var e)) detail = e.GetString() ?? string.Empty;
            }
            catch { /* тело не JSON */ }
            throw new MicrosoftAuthException(string.IsNullOrWhiteSpace(detail)
                ? $"Minecraft отклонил запрос ({(int)response.StatusCode})."
                : $"Minecraft отклонил запрос: {detail}");
        }
    }

    public Task SaveAsync() => SaveCoreAsync();

    private async Task SaveCoreAsync(bool raise = true)
    {
        await _gate.WaitAsync();
        try
        {
            foreach (var account in Accounts) account.IsActive = ReferenceEquals(account, Active);
            var state = new AccountsState
            {
                ActiveId = Active?.Id,
                Accounts = Accounts.ToList()
            };
            await JsonFile.WriteAsync(_paths.AccountsFile, state);
        }
        finally
        {
            _gate.Release();
        }
        if (raise) Changed?.Invoke(this, EventArgs.Empty);
    }

    public static string OfflineUuid(string nickname)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + nickname));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        var hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }
}
