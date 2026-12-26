using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>
/// NekoID — единый профиль лаунчера: 1) NekoID + пароль (PBKDF2, синхронизируется с приватным
/// репозиторием wyou25f/NekoID), 2) GitHub (Device Flow), 3) Microsoft (Device Flow).
/// Привязанные GitHub/Microsoft аккаунты объединяются в NekoID; режим определяет ветку SkinNeko.
/// </summary>
public sealed class NekoIdService
{
    public const string CloudRepo = "wyou25f/NekoID";
    public const string CloudAlg = "PBKDF2-SHA256";
    public const int CloudPbkdf2Iterations = 150_000;

    private const string CloudApi = "https://api.github.com/repos/" + CloudRepo;
    private const string CloudFileName = "accounts.json";
    private const int LegacyPbkdf2Iterations = 120_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    private readonly AppPaths _paths;
    private readonly GitHubService _gitHub;
    private readonly AccountService _accounts;
    private readonly bool _useCloud;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _savedToken;
    private bool _loaded;

    public ObservableCollection<NekoIdAccount> Accounts { get; } = new();
    public NekoIdAccount? Active { get; private set; }
    public event EventHandler? Changed;

    /// <summary>local — облако не подключено; pending — есть токен, ждём синхронизацию; synced — всё в облаке; error — ошибка доступа.</summary>
    public string CloudStatus { get; private set; } = "local";
    public string CloudMessage { get; private set; } = "Облако NekoID не подключено: войдите через GitHub или укажите fine-grained PAT.";
    public string CloudStatusLabel => CloudStatus switch
    {
        "synced" => "облако подключено",
        "error" => "ошибка облака",
        "pending" => "синхронизация…",
        _ => "локально"
    };
    public bool HasCloudToken => ResolveCloudToken() is not null;
    public string CloudTokenSource => !string.IsNullOrWhiteSpace(_savedToken)
        ? "fine-grained PAT"
        : _gitHub.Session is { } s ? $"GitHub-сессия {s.Login}" : "нет токена";

    public NekoIdService(AppPaths paths, GitHubService gitHub, AccountService accounts, bool useCloud = true)
    {
        _paths = paths;
        _gitHub = gitHub;
        _accounts = accounts;
        _useCloud = useCloud;
        _gitHub.SessionChanged += OnGitHubSessionChanged;
        _accounts.Changed += OnAccountsChanged;
    }

    private void OnGitHubSessionChanged(object? sender, EventArgs e)
    {
        if (_loaded) StartBackgroundSync();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnAccountsChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Поднимает фоновую синхронизацию с wyou25f/NekoID, если есть токен (PAT или GitHub-сессия).</summary>
    public void StartBackgroundSync()
    {
        if (!_loaded || !_useCloud) return;
        if (ResolveCloudToken() is null)
        {
            SetCloudState("local", "Облако NekoID не подключено: войдите через GitHub с доступом к приватному репозиторию wyou25f/NekoID или укажите fine-grained PAT.");
            return;
        }
        _ = SyncInBackgroundAsync();
    }

    public async Task LoadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _savedToken = null;
            if (_useCloud)
            {
                var tok = await JsonFile.ReadAsync<NekoIdCloudToken>(_paths.NekoIdCloudFile);
                if (!string.IsNullOrWhiteSpace(tok?.Token)) _savedToken = tok!.Token.Trim();
            }

            var state = await JsonFile.ReadAsync<NekoIdState>(_paths.NekoIdFile);
            Accounts.Clear();
            if (state?.Accounts is not null)
            {
                foreach (var account in state.Accounts)
                {
                    if (string.IsNullOrWhiteSpace(account.Id)) continue;
                    account.Id = account.Id.Trim();
                    account.Mode = NormalizeMode(account.Mode);
                    Accounts.Add(account);
                }
            }
            Active = Accounts.FirstOrDefault(a => string.Equals(a.Id, state?.ActiveId, StringComparison.OrdinalIgnoreCase));
            _loaded = true;
            CloudStatus = ResolveCloudToken() is not null ? "pending" : "local";
            CloudMessage = ResolveCloudToken() is not null
                ? $"Облако NekoID: {CloudRepo} ({CloudTokenSource}). Ожидаем синхронизацию…"
                : "Облако NekoID не подключено: войдите через GitHub с доступом к приватному репозиторию wyou25f/NekoID или укажите fine-grained PAT.";
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveLocalAsync(bool silent = false)
    {
        var state = new NekoIdState
        {
            ActiveId = Active?.Id,
            Accounts = Accounts.Select(Clone).ToList()
        };
        await JsonFile.WriteAsync(_paths.NekoIdFile, state);
        if (!silent) Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetCloudState(string status, string message)
    {
        CloudStatus = status;
        CloudMessage = message;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static NekoIdAccount Clone(NekoIdAccount a) => new()
    {
        Id = a.Id,
        Nick = a.Nick,
        Mode = a.Mode,
        PasswordSalt = a.PasswordSalt,
        PasswordHash = a.PasswordHash,
        PasswordAlg = a.PasswordAlg,
        PasswordIterations = a.PasswordIterations,
        GitHubLogin = a.GitHubLogin,
        MicrosoftUuid = a.MicrosoftUuid,
        MicrosoftName = a.MicrosoftName,
        CreatedUtc = a.CreatedUtc
    };

    private static string NormalizeMode(string? mode)
        => string.Equals(mode, "online", StringComparison.OrdinalIgnoreCase) ? "online" : "offline";

    public static bool IsValidId(string? id)
        => !string.IsNullOrWhiteSpace(id) && id.Length is >= 3 and <= 16 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static void ValidateId(string id, string field = "NekoID")
    {
        if (!IsValidId(id))
            throw new InvalidOperationException($"{field}: 3–16 символов — латиница, цифры и подчёркивание.");
    }

    // ===================== Хэширование (формат общий с сайтом SkinNeko) =====================

    private static bool IsSiteHash(NekoIdAccount a)
        => string.Equals(a.PasswordAlg, CloudAlg, StringComparison.OrdinalIgnoreCase) && a.PasswordIterations is > 0;

    public static bool IsCloudCompatible(NekoIdAccount a) => a.HasPassword && IsSiteHash(a);

    /// <summary>PBKDF2-HMAC-SHA256 как на сайте: соль — UTF-8 байты hex-строки соли.</summary>
    private static string ComputeSiteHashHex(string saltHex, string password, int iterations)
    {
        var salt = Encoding.UTF8.GetBytes(saltHex);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>Старый локальный формат лаунчера: соль — сырые байты из hex, 120 000 итераций.</summary>
    private static string ComputeLegacyHashHex(string saltHex, string password)
    {
        var salt = Convert.FromHexString(saltHex);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, LegacyPbkdf2Iterations, HashAlgorithmName.SHA256, HashBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static (string SaltHex, string HashHex) HashPasswordNew(string password)
    {
        var saltHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(SaltBytes)).ToLowerInvariant();
        return (saltHex, ComputeSiteHashHex(saltHex, password, CloudPbkdf2Iterations));
    }

    private static bool VerifyPassword(NekoIdAccount account, string password)
    {
        if (!account.HasPassword) return false;
        try
        {
            string actual;
            if (IsSiteHash(account))
                actual = ComputeSiteHashHex(account.PasswordSalt!, password, account.PasswordIterations!.Value);
            else if (string.IsNullOrEmpty(account.PasswordAlg))
                actual = ComputeLegacyHashHex(account.PasswordSalt!, password);
            else
                return false;
            var expected = Convert.FromHexString(account.PasswordHash!);
            var got = Convert.FromHexString(actual);
            return CryptographicOperations.FixedTimeEquals(expected, got);
        }
        catch
        {
            return false;
        }
    }

    // ===================== Облако wyou25f/NekoID =====================

    private string? ResolveCloudToken()
        => !_useCloud ? null : (!string.IsNullOrWhiteSpace(_savedToken) ? _savedToken : _gitHub.Session?.AccessToken);

    public async Task SetCloudTokenAsync(string token)
    {
        token = (token ?? string.Empty).Trim();
        if (token.Length == 0)
            throw new InvalidOperationException("Вставьте fine-grained PAT с правом Contents: Read and write на приватный репозиторий wyou25f/NekoID.");
        await _gate.WaitAsync();
        try
        {
            _savedToken = token;
            await JsonFile.WriteAsync(_paths.NekoIdCloudFile, new NekoIdCloudToken { Token = token, SavedUtc = DateTime.UtcNow });
            SetCloudState("pending", $"Токен сохранён — синхронизируем с приватным репозиторием {CloudRepo}…");
        }
        finally { _gate.Release(); }
    }

    public async Task ClearCloudTokenAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _savedToken = null;
            try { if (File.Exists(_paths.NekoIdCloudFile)) File.Delete(_paths.NekoIdCloudFile); } catch { /* не критично */ }
            if (ResolveCloudToken() is not null)
                SetCloudState("pending", "PAT удалён — используется GitHub-сессия лаунчера.");
            else
                SetCloudState("local", "Токен облака удалён: новые NekoID снова хранятся только на этом компьютере.");
        }
        finally { _gate.Release(); }
    }

    private async Task SyncInBackgroundAsync()
    {
        try { await SyncAsync(); }
        catch (Exception ex) when (ex is GitHubException or InvalidOperationException) { /* статус и сообщение уже выставлены */ }
        catch { /* фоновая синхронизация не должна ронять лаунчер */ }
    }

    /// <summary>Двусторонняя синхронизация: облако — источник истины для парольных NekoID, локальные отправляются в облако.</summary>
    public async Task<(int Pulled, int Pushed)> SyncAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var token = ResolveCloudToken()
                ?? throw new InvalidOperationException($"Облако NekoID не подключено: войдите через GitHub с доступом к приватному репозиторию {CloudRepo} или вставьте fine-grained PAT в блоке «Облако NekoID».");

            CloudStore store;
            try { store = await CloudFetchAsync(token); }
            catch (GitHubException ex) { SetCloudState("error", ex.Message); throw; }

            var pulled = 0;
            foreach (var pair in store.Accounts.ToList())
            {
                if (pair.Value is not JsonObject rec) continue;
                if (!TryParseRemote(rec, pair.Key, out var remote)) continue;
                var local = FindLocal(remote.Id);
                if (local is null)
                {
                    Accounts.Add(remote);
                    pulled++;
                }
                else if (ApplyRemote(local, remote))
                {
                    pulled++;
                }
            }

            var pushed = 0;
            foreach (var account in Accounts.ToList())
            {
                if (!IsCloudCompatible(account)) continue;
                if (store.GetRecord(account.Id) is not null) continue;
                store.Upsert(account);
                pushed++;
            }

            if (pushed > 0)
            {
                try { await CloudSaveAsync(token, store, $"NekoID: синхронизация ({pushed} новых)"); }
                catch (GitHubException ex) { SetCloudState("error", ex.Message); throw; }
            }

            await SaveLocalAsync(silent: true);
            SetCloudState("synced", pulled + pushed > 0
                ? $"Синхронизировано с приватным репозиторием {CloudRepo}: получено {pulled}, отправлено {pushed}."
                : $"NekoID синхронизированы с приватным репозиторием {CloudRepo}.");
            return (pulled, pushed);
        }
        finally
        {
            _gate.Release();
        }
    }

    private NekoIdAccount? FindLocal(string id)
        => Accounts.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));

    private async Task<CloudStore> CloudFetchAsync(string token, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{CloudApi}/contents/{CloudFileName}?t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
        AddGitHubHeaders(request, token);

        HttpResponseMessage response;
        string text;
        try
        {
            using var timeout = Net.Timeout(TimeSpan.FromSeconds(25), ct);
            response = await Net.Client.SendAsync(request, timeout.Token);
            text = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new GitHubException("Нет связи с GitHub API для облака NekoID. Проверьте интернет и повторите.", ex);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // 404 может значить и «файла ещё нет», и «репозиторий/токен недоступен» — проверяем сам репозиторий.
                if (await CloudRepoExistsAsync(token, ct)) return NewStore();
                throw new GitHubException(CloudError(HttpStatusCode.NotFound, "чтении"));
            }
            if (!response.IsSuccessStatusCode)
                throw new GitHubException(CloudError(response.StatusCode, "чтении"));

            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                var sha = root.TryGetProperty("sha", out var shaEl) ? shaEl.GetString() : null;
                var content = root.TryGetProperty("content", out var contentEl) ? contentEl.GetString() ?? string.Empty : string.Empty;
                var raw = Convert.FromBase64String(content.Replace("\n", string.Empty).Replace("\r", string.Empty));
                var storeObj = JsonNode.Parse(Encoding.UTF8.GetString(raw)) as JsonObject
                               ?? throw new JsonException("accounts.json не является объектом.");
                if (storeObj["accounts"] is not JsonObject) storeObj["accounts"] = new JsonObject();
                return new CloudStore { Sha = sha, Root = storeObj };
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                throw new GitHubException($"Файл {CloudFileName} в приватном репозитории {CloudRepo} повреждён.", ex);
            }
        }
    }

    private async Task<bool> CloudRepoExistsAsync(string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{CloudRepo}");
        AddGitHubHeaders(request, token);
        try
        {
            using var timeout = Net.Timeout(TimeSpan.FromSeconds(25), ct);
            using var response = await Net.Client.SendAsync(request, timeout.Token);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new GitHubException("Нет связи с GitHub API для облака NekoID. Проверьте интернет и повторите.", ex);
        }
    }

    private async Task CloudSaveAsync(string token, CloudStore store, string message, CancellationToken ct = default)
    {
        store.Root["schema"] = 1;
        store.Root["updatedUtc"] = DateTime.UtcNow.ToString("o");
        var json = store.Root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }) + "\n";

        var body = new Dictionary<string, object?>
        {
            ["message"] = message,
            ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(json)),
            ["branch"] = "main"
        };
        if (!string.IsNullOrEmpty(store.Sha)) body["sha"] = store.Sha;

        using var request = new HttpRequestMessage(HttpMethod.Put, $"{CloudApi}/contents/{CloudFileName}");
        AddGitHubHeaders(request, token);
        request.Content = new StringContent(JsonSerializer.Serialize(body, JsonFile.Options), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        string text;
        try
        {
            using var timeout = Net.Timeout(TimeSpan.FromSeconds(30), ct);
            response = await Net.Client.SendAsync(request, timeout.Token);
            text = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new GitHubException("Нет связи с GitHub API для облака NekoID. Проверьте интернет и повторите.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new GitHubException(CloudError(response.StatusCode, "сохранении"));
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("content", out var c) &&
                    c.TryGetProperty("sha", out var shaEl))
                    store.Sha = shaEl.GetString();
            }
            catch (JsonException) { /* sha обновится при следующем чтении */ }
        }
    }

    private static string CloudError(HttpStatusCode status, string what)
    {
        var code = (int)status;
        return code switch
        {
            401 => $"GitHub не принял токен (401) при {what} облака NekoID. Проверьте, что токен скопирован полностью и не истёк.",
            403 => $"Нет доступа к приватному репозиторию {CloudRepo} (403) при {what} облака NekoID. Нужен GitHub-аккаунт с доступом к репозиторию или fine-grained PAT с правом Contents: Read and write. Если это старая GitHub-сессия лаунчера — выйдите из GitHub и войдите заново (нужен scope repo).",
            404 => $"Приватный репозиторий {CloudRepo} не найден или токену не выдан к нему доступ (404) при {what} облака NekoID. Войдите через GitHub с доступом к репозиторию (scope repo) или укажите fine-grained PAT с правом Contents: Read and write.",
            409 => $"Конфликт версий {CloudFileName} (409) при {what} облака NekoID — повторите ещё раз.",
            422 => $"GitHub отклонил запрос (422) при {what} облака NekoID.",
            _ => $"GitHub ответил ошибкой {code} при {what} облака NekoID."
        };
    }

    private static void AddGitHubHeaders(HttpRequestMessage request, string token)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.TryAddWithoutValidation("User-Agent", "NekoCraft");
    }

    private static CloudStore NewStore() => new()
    {
        Sha = null,
        Root = new JsonObject
        {
            ["schema"] = 1,
            ["accounts"] = new JsonObject()
        }
    };

    private static string? GetString(JsonObject obj, string name)
        => obj[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int? GetInt(JsonObject obj, string name)
        => obj[name] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static bool TryParseRemote(JsonObject rec, string key, out NekoIdAccount account)
    {
        account = null!;
        try
        {
            var id = GetString(rec, "id");
            if (string.IsNullOrWhiteSpace(id)) id = key;
            if (!IsValidId(id)) return false;
            var alg = GetString(rec, "alg");
            if (!string.Equals(alg, CloudAlg, StringComparison.OrdinalIgnoreCase)) return false;
            var salt = GetString(rec, "salt");
            var hash = GetString(rec, "hash");
            if (string.IsNullOrWhiteSpace(salt) || string.IsNullOrWhiteSpace(hash)) return false;
            var iterations = GetInt(rec, "iterations");
            if (iterations is null or <= 0) return false;
            var created = DateTime.UtcNow;
            var createdText = GetString(rec, "createdAt");
            if (!string.IsNullOrWhiteSpace(createdText) && DateTime.TryParse(createdText, out var parsed))
                created = parsed.ToUniversalTime();
            account = new NekoIdAccount
            {
                Id = id,
                Nick = GetString(rec, "nick") ?? string.Empty,
                Mode = NormalizeMode(GetString(rec, "mode")),
                PasswordSalt = salt,
                PasswordHash = hash,
                PasswordAlg = CloudAlg,
                PasswordIterations = iterations,
                CreatedUtc = created
            };
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool ApplyRemote(NekoIdAccount target, NekoIdAccount remote)
    {
        var changed =
            !string.Equals(target.Nick, remote.Nick, StringComparison.Ordinal) ||
            !string.Equals(target.Mode, remote.Mode, StringComparison.Ordinal) ||
            !string.Equals(target.PasswordAlg, remote.PasswordAlg, StringComparison.OrdinalIgnoreCase) ||
            target.PasswordIterations != remote.PasswordIterations ||
            !string.Equals(target.PasswordSalt, remote.PasswordSalt, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(target.PasswordHash, remote.PasswordHash, StringComparison.OrdinalIgnoreCase);
        target.Nick = remote.Nick;
        target.Mode = remote.Mode;
        target.PasswordAlg = remote.PasswordAlg;
        target.PasswordIterations = remote.PasswordIterations;
        target.PasswordSalt = remote.PasswordSalt;
        target.PasswordHash = remote.PasswordHash;
        return changed;
    }

    private sealed class CloudStore
    {
        public string? Sha { get; set; }
        public JsonObject Root { get; set; } = new();

        public JsonObject Accounts
        {
            get
            {
                if (Root["accounts"] is JsonObject obj) return obj;
                obj = new JsonObject();
                Root["accounts"] = obj;
                return obj;
            }
        }

        public string? FindKey(string id)
        {
            foreach (var pair in Accounts)
            {
                if (string.Equals(pair.Key, id, StringComparison.OrdinalIgnoreCase))
                    return pair.Key;
            }
            return null;
        }

        public JsonObject? GetRecord(string id)
        {
            var key = FindKey(id);
            return key is null ? null : Accounts[key] as JsonObject;
        }

        public void Upsert(NekoIdAccount account)
        {
            var key = FindKey(account.Id);
            var existing = key is null ? null : Accounts[key] as JsonObject;
            var recordId = existing is not null ? (GetString(existing, "id") ?? account.Id) : account.Id;
            var rec = new JsonObject
            {
                ["id"] = recordId,
                ["nick"] = account.Nick ?? string.Empty,
                ["mode"] = account.IsOnline ? "online" : "offline",
                ["alg"] = CloudAlg,
                ["iterations"] = account.PasswordIterations ?? CloudPbkdf2Iterations,
                ["salt"] = account.PasswordSalt,
                ["hash"] = account.PasswordHash,
                ["createdAt"] = existing is not null && GetString(existing, "createdAt") is { Length: > 0 } created
                    ? created
                    : account.CreatedUtc.ToString("o"),
                ["updatedAt"] = DateTime.UtcNow.ToString("o")
            };
            if (key is not null) Accounts.Remove(key);
            Accounts[recordId] = rec;
        }
    }

    // ===================== Регистрация и вход =====================

    /// <summary>Создаёт новый NekoID с паролем и сразу делает его активным; при подключённом облаке сохраняет в wyou25f/NekoID.</summary>
    public async Task<NekoIdAccount> RegisterAsync(string id, string password, string mode, string? nick)
    {
        id = (id ?? string.Empty).Trim();
        ValidateId(id);
        if (string.IsNullOrEmpty(password) || password.Length < 6)
            throw new InvalidOperationException("Пароль NekoID должен быть не короче 6 символов.");
        nick = (nick ?? string.Empty).Trim();
        if (nick.Length > 0 && !ProfileService.IsValidNickname(nick))
            throw new InvalidOperationException("Ник Minecraft: 3–16 символов — латиница, цифры и подчёркивание.");
        mode = NormalizeMode(mode);

        await _gate.WaitAsync();
        try
        {
            var token = ResolveCloudToken();
            CloudStore? store = null;
            if (token is not null)
            {
                try { store = await CloudFetchAsync(token); }
                catch (GitHubException ex) { SetCloudState("error", ex.Message); throw; }
                if (store.GetRecord(id) is not null)
                    throw new InvalidOperationException($"NekoID «{id}» уже зарегистрирован в облаке {CloudRepo}. Войдите в него или выберите другой логин.");
            }
            if (FindLocal(id) is not null)
                throw new InvalidOperationException($"NekoID «{id}» уже зарегистрирован на этом компьютере.");

            var (saltHex, hashHex) = HashPasswordNew(password);
            var account = new NekoIdAccount
            {
                Id = id,
                Nick = nick,
                Mode = mode,
                PasswordSalt = saltHex,
                PasswordHash = hashHex,
                PasswordAlg = CloudAlg,
                PasswordIterations = CloudPbkdf2Iterations,
                CreatedUtc = DateTime.UtcNow
            };

            if (token is not null && store is not null)
            {
                try
                {
                    store.Upsert(account);
                    await CloudSaveAsync(token, store, "NekoID: регистрация " + id);
                }
                catch (GitHubException ex) { SetCloudState("error", ex.Message); throw; }
            }

            Accounts.Add(account);
            Active = account;
            await SaveLocalAsync(silent: true);
            if (token is not null)
                SetCloudState("synced", $"NekoID «{id}» создан в облаке {CloudRepo} (пароль хранится только как PBKDF2-хэш).");
            else
                SetCloudState("local", $"NekoID «{id}» создан локально: облако не подключено. Войдите через GitHub с доступом к {CloudRepo} или укажите PAT — и он автоматически уедет в облако.");
            return account;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Вход по NekoID и паролю: сначала проверяем облако wyou25f/NekoID, затем локальные записи (с миграцией хэша в облачный формат).</summary>
    public async Task<NekoIdAccount> SignInAsync(string id, string password)
    {
        id = (id ?? string.Empty).Trim();
        if (id.Length == 0) throw new InvalidOperationException("Введите NekoID.");
        if (string.IsNullOrEmpty(password)) throw new InvalidOperationException("Введите пароль NekoID.");

        await _gate.WaitAsync();
        try
        {
            var token = ResolveCloudToken();
            CloudStore? store = null;
            NekoIdAccount? remote = null;
            if (token is not null)
            {
                try { store = await CloudFetchAsync(token); }
                catch (GitHubException ex) { SetCloudState("error", ex.Message); throw; }
                var rec = store.GetRecord(id);
                if (rec is not null && TryParseRemote(rec, id, out var parsed))
                    remote = parsed;
            }

            if (remote is not null)
            {
                if (!VerifyPassword(remote, password))
                    throw new InvalidOperationException("Неверный пароль NekoID.");
                var local = FindLocal(remote.Id);
                if (local is null)
                {
                    local = remote;
                    Accounts.Add(local);
                }
                else
                {
                    ApplyRemote(local, remote);
                }
                Active = local;
                await SaveLocalAsync(silent: true);
                SetCloudState("synced", $"NekoID «{local.Id}» подтверждён в облаке {CloudRepo}.");
                return local;
            }

            var account = FindLocal(id)
                ?? throw new InvalidOperationException(token is null
                    ? $"NekoID «{id}» не найден на этом компьютере. Зарегистрируйте его или войдите через GitHub/Microsoft."
                    : $"NekoID «{id}» не найден ни в облаке {CloudRepo}, ни на этом компьютере.");
            if (!account.HasPassword)
                throw new InvalidOperationException($"У NekoID «{account.Id}» нет пароля — войдите через GitHub или Microsoft.");
            if (!string.IsNullOrEmpty(account.PasswordAlg) && !IsSiteHash(account))
                throw new InvalidOperationException($"У NekoID «{account.Id}» устаревший браузерный формат пароля (SHA-256) — облако его не примет. Создайте новый NekoID или войдите через GitHub/Microsoft.");
            if (!VerifyPassword(account, password))
                throw new InvalidOperationException("Неверный пароль NekoID.");

            // Старый локальный хэш (120 000 итераций, сырая соль) пересчитываем в облачный формат — пароль теперь есть.
            var oldSalt = account.PasswordSalt;
            var oldHash = account.PasswordHash;
            var oldAlg = account.PasswordAlg;
            var oldIterations = account.PasswordIterations;
            var upgraded = !IsCloudCompatible(account);
            if (upgraded)
            {
                var (saltHex, hashHex) = HashPasswordNew(password);
                account.PasswordSalt = saltHex;
                account.PasswordHash = hashHex;
                account.PasswordAlg = CloudAlg;
                account.PasswordIterations = CloudPbkdf2Iterations;
            }

            if (token is not null && IsCloudCompatible(account) && store is not null)
            {
                try
                {
                    if (store.GetRecord(account.Id) is null)
                    {
                        store.Upsert(account);
                        await CloudSaveAsync(token, store, "NekoID: регистрация " + account.Id);
                    }
                }
                catch (GitHubException ex)
                {
                    if (upgraded)
                    {
                        account.PasswordSalt = oldSalt;
                        account.PasswordHash = oldHash;
                        account.PasswordAlg = oldAlg;
                        account.PasswordIterations = oldIterations;
                    }
                    SetCloudState("error", ex.Message);
                    throw;
                }
            }

            Active = account;
            await SaveLocalAsync(silent: true);
            if (token is not null)
                SetCloudState("synced", $"NekoID «{account.Id}» сохранён в облаке {CloudRepo}.");
            else
                SetCloudState("local", upgraded
                    ? $"Пароль NekoID «{account.Id}» переведён в облачный формат PBKDF2; чтобы он уехал в {CloudRepo}, подключите GitHub или PAT."
                    : $"NekoID «{account.Id}» подтверждён локально: облако не подключено.");
            return account;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Вход через GitHub (Device Flow): привязывает GitHub-логин к активному NekoID,
    /// либо входит в уже привязанный NekoID, либо создаёт новый NekoID.
    /// </summary>
    public async Task<NekoIdAccount> SignInOrLinkGitHubAsync(string githubLogin, string? nick = null)
    {
        githubLogin = (githubLogin ?? string.Empty).Trim();
        if (githubLogin.Length == 0) throw new InvalidOperationException("GitHub не вернул логин пользователя.");

        await _gate.WaitAsync();
        try
        {
            if (Active is not null)
            {
                var other = Accounts.FirstOrDefault(a =>
                    !ReferenceEquals(a, Active) && a.HasGitHub &&
                    string.Equals(a.GitHubLogin, githubLogin, StringComparison.OrdinalIgnoreCase));
                if (other is not null)
                    throw new InvalidOperationException($"GitHub «{githubLogin}» уже привязан к NekoID «{other.Id}». Войдите в него или отвяжите GitHub.");
                Active.GitHubLogin = githubLogin;
                if (string.IsNullOrWhiteSpace(Active.Nick) && !string.IsNullOrWhiteSpace(nick) && ProfileService.IsValidNickname(nick!))
                    Active.Nick = nick!.Trim();
                await SaveLocalAsync();
                return Active;
            }

            var existing = Accounts.FirstOrDefault(a => a.HasGitHub &&
                string.Equals(a.GitHubLogin, githubLogin, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                Active = existing;
                await SaveLocalAsync();
                return existing;
            }

            var id = MakeUniqueId(githubLogin, "gh");
            var account = new NekoIdAccount
            {
                Id = id,
                Nick = !string.IsNullOrWhiteSpace(nick) && ProfileService.IsValidNickname(nick!) ? nick!.Trim() : id,
                Mode = "offline",
                GitHubLogin = githubLogin,
                CreatedUtc = DateTime.UtcNow
            };
            Accounts.Add(account);
            Active = account;
            await SaveLocalAsync();
            return account;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Вход через Microsoft: привязывает Microsoft-аккаунт к активному NekoID (режим online),
    /// либо входит в уже привязанный NekoID, либо создаёт новый NekoID.
    /// </summary>
    public async Task<NekoIdAccount> SignInOrLinkMicrosoftAsync(Account microsoft)
    {
        if (microsoft is not { IsMicrosoft: true } || string.IsNullOrWhiteSpace(microsoft.Uuid))
            throw new InvalidOperationException("Нужен аккаунт Microsoft с полученным UUID.");

        await _gate.WaitAsync();
        try
        {
            if (Active is not null)
            {
                var other = Accounts.FirstOrDefault(a =>
                    !ReferenceEquals(a, Active) && a.HasMicrosoft &&
                    string.Equals(a.MicrosoftUuid, microsoft.Uuid, StringComparison.OrdinalIgnoreCase));
                if (other is not null)
                    throw new InvalidOperationException($"Microsoft «{microsoft.Name}» уже привязан к NekoID «{other.Id}». Войдите в него или отвяжите Microsoft.");
                Active.MicrosoftUuid = microsoft.Uuid;
                Active.MicrosoftName = microsoft.Name;
                Active.Mode = "online";
                if (string.IsNullOrWhiteSpace(Active.Nick) || !ProfileService.IsValidNickname(Active.Nick))
                    Active.Nick = microsoft.Name;
                await SaveLocalAsync();
                return Active;
            }

            var existing = Accounts.FirstOrDefault(a => a.HasMicrosoft &&
                string.Equals(a.MicrosoftUuid, microsoft.Uuid, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.MicrosoftName = microsoft.Name;
                existing.Mode = "online";
                if (string.IsNullOrWhiteSpace(existing.Nick)) existing.Nick = microsoft.Name;
                Active = existing;
                await SaveLocalAsync();
                return existing;
            }

            var id = MakeUniqueId(microsoft.Name, "ms");
            var account = new NekoIdAccount
            {
                Id = id,
                Nick = ProfileService.IsValidNickname(microsoft.Name) ? microsoft.Name : id,
                Mode = "online",
                MicrosoftUuid = microsoft.Uuid,
                MicrosoftName = microsoft.Name,
                CreatedUtc = DateTime.UtcNow
            };
            Accounts.Add(account);
            Active = account;
            await SaveLocalAsync();
            return account;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetNickAsync(NekoIdAccount account, string? nick)
    {
        nick = (nick ?? string.Empty).Trim();
        if (nick.Length > 0 && !ProfileService.IsValidNickname(nick))
            throw new InvalidOperationException("Ник Minecraft: 3–16 символов — латиница, цифры и подчёркивание.");

        await _gate.WaitAsync();
        try
        {
            var token = ResolveCloudToken();
            var oldNick = account.Nick;
            account.Nick = nick;
            if (token is not null && IsCloudCompatible(account))
            {
                try
                {
                    var store = await CloudFetchAsync(token);
                    store.Upsert(account);
                    await CloudSaveAsync(token, store, "NekoID: ник " + account.Id);
                }
                catch (GitHubException ex)
                {
                    account.Nick = oldNick;
                    SetCloudState("error", ex.Message);
                    throw;
                }
            }
            await SaveLocalAsync(silent: true);
            if (token is not null && IsCloudCompatible(account))
                SetCloudState("synced", $"Ник NekoID «{account.Id}» сохранён в облаке {CloudRepo}.");
            else if (token is not null)
                SetCloudState("synced", $"Ник NekoID «{account.Id}» сохранён локально (у аккаунта нет пароля для облака).");
            else
                SetCloudState("local", $"Ник NekoID «{account.Id}» сохранён локально: облако не подключено.");
        }
        finally { _gate.Release(); }
    }

    public async Task UnlinkGitHubAsync(NekoIdAccount account)
    {
        await _gate.WaitAsync();
        try
        {
            if (account.HasGitHub && !account.HasPassword && !account.HasMicrosoft)
                throw new InvalidOperationException("Это единственный способ входа в NekoID. Сначала задайте пароль или привяжите Microsoft.");
            account.GitHubLogin = null;
            await SaveLocalAsync();
        }
        finally { _gate.Release(); }
    }

    public async Task UnlinkMicrosoftAsync(NekoIdAccount account)
    {
        await _gate.WaitAsync();
        try
        {
            if (account.HasMicrosoft && !account.HasPassword && !account.HasGitHub)
                throw new InvalidOperationException("Это единственный способ входа в NekoID. Сначала задайте пароль или привяжите GitHub.");
            account.MicrosoftUuid = null;
            account.MicrosoftName = null;
            account.Mode = "offline";
            await SaveLocalAsync();
        }
        finally { _gate.Release(); }
    }

    public async Task SignOutAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Active = null;
            await SaveLocalAsync();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Строит уникальный валидный NekoID из произвольного логина/ника.</summary>
    private string MakeUniqueId(string source, string prefix)
    {
        var cleaned = new string((source ?? string.Empty)
            .Where(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            .ToArray());
        if (cleaned.Length < 3) cleaned = prefix + cleaned;
        if (cleaned.Length > 16) cleaned = cleaned[..16];
        if (cleaned.Length < 3) cleaned = prefix + "player";

        var candidate = cleaned;
        var attempt = 1;
        while (Accounts.Any(a => string.Equals(a.Id, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            var suffix = "_" + attempt.ToString();
            var maxBase = Math.Max(1, 16 - suffix.Length);
            candidate = cleaned[..Math.Min(cleaned.Length, maxBase)] + suffix;
            attempt++;
            if (attempt > 9999)
                throw new InvalidOperationException("Не удалось подобрать свободный NekoID.");
        }
        return candidate;
    }
}
