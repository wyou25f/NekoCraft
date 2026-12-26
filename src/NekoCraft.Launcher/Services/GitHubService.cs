using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class GitHubException : Exception
{
    public GitHubException(string message) : base(message) { }
    public GitHubException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Вход через GitHub (device flow) и публикация скинов/плащей в каталог через Pull Request.</summary>
public sealed class GitHubService
{
    private const string Api = "https://api.github.com";
    private readonly AppPaths _paths;
    private readonly SettingsService _settings;
    private readonly SemaphoreSlim _sessionGate = new(1, 1);

    public GitHubSession? Session { get; private set; }
    public event EventHandler? SessionChanged;

    public GitHubService(AppPaths paths, SettingsService settings)
    {
        _paths = paths;
        _settings = settings;
    }

    public const string DefaultClientId = "Iv1.b507a08c87ecfe98";

    public string ClientId
    {
        get
        {
            var configured = _settings.Current.GitHubClientId.Trim();
            return string.IsNullOrWhiteSpace(configured) ? DefaultClientId : configured;
        }
    }

    public async Task LoadAsync()
    {
        var session = await JsonFile.ReadAsync<GitHubSession>(_paths.GitHubFile);
        Session = session is { AccessToken.Length: > 0 } ? session : null;
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<GitHubDeviceCode> StartDeviceCodeAsync(CancellationToken ct = default)
    {
        var clientId = ClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            throw new GitHubException("Не указан GitHub Client ID. Добавьте его в настройках лаунчера (раздел «Аккаунты и скины»).");

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/device/code");
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scope"] = "public_repo"
        });

        try
        {
            using var timeout = Net.Timeout(TimeSpan.FromSeconds(25), ct);
            using var response = await Net.Client.SendAsync(request, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new GitHubException(ExplainStartError(response.StatusCode, body));
            var code = JsonSerializer.Deserialize<GitHubDeviceCode>(body, JsonFile.Options)
                       ?? throw new GitHubException("GitHub вернул пустой ответ при запросе кода.");
            if (string.IsNullOrWhiteSpace(code.DeviceCode) || string.IsNullOrWhiteSpace(code.UserCode))
                throw new GitHubException("GitHub не выдал код устройства. Проверьте настройки OAuth App (должен быть включён Device Flow).");
            return code;
        }
        catch (GitHubException) { throw; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new GitHubException("Не удалось связаться с GitHub: " + Fmt.WithoutCodes(ex.Message), ex);
        }
    }

    private static string ExplainStartError(HttpStatusCode status, string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var error = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
            var desc = doc.RootElement.TryGetProperty("error_description", out var d) ? d.GetString() : null;
            if (error == "device_flow_disabled")
                return "В вашем GitHub OAuth App отключён Device Flow. Включите галочку «Enable Device Flow» в настройках приложения на GitHub.";
            if (!string.IsNullOrWhiteSpace(desc)) return $"GitHub: {desc}";
            if (!string.IsNullOrWhiteSpace(error)) return $"GitHub: {error}";
        }
        catch { /* not json */ }
        return status == HttpStatusCode.NotFound
            ? "GitHub OAuth App с таким Client ID не найден. Проверьте GitHub Client ID в настройках."
            : $"GitHub ответил ошибкой {(int)status}.";
    }

    public async Task<GitHubSession> PollAsync(
        GitHubDeviceCode code, string clientId, Action<string>? status = null, CancellationToken ct = default)
    {
        var interval = Math.Max(code.IntervalSeconds, 5);
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(code.ExpiresInSeconds, 60));

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            status?.Invoke("Ожидаем подтверждение на сайте GitHub…");
            await Task.Delay(TimeSpan.FromSeconds(interval), ct);

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token");
            request.Headers.Accept.Clear();
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["device_code"] = code.DeviceCode,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
            });

            string body;
            try
            {
                using var timeout = Net.Timeout(TimeSpan.FromSeconds(25), ct);
                using var response = await Net.Client.SendAsync(request, timeout.Token);
                body = await response.Content.ReadAsStringAsync(timeout.Token);
                if (!response.IsSuccessStatusCode)
                    throw new GitHubException($"GitHub ответил ошибкой {(int)response.StatusCode} при проверке кода.");
            }
            catch (GitHubException) { throw; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new GitHubException("Не удалось связаться с GitHub: " + Fmt.WithoutCodes(ex.Message), ex);
            }

            string? token = null;
            string? error = null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("access_token", out var t)) token = t.GetString();
                if (doc.RootElement.TryGetProperty("error", out var e)) error = e.GetString();
            }
            catch (JsonException ex)
            {
                throw new GitHubException("GitHub вернул неожиданный ответ.", ex);
            }

            if (!string.IsNullOrWhiteSpace(token))
            {
                var login = await GetLoginAsync(token, ct);
                var session = new GitHubSession { AccessToken = token, Login = login, SavedUtc = DateTime.UtcNow };
                await SaveSessionAsync(session);
                return session;
            }

            switch (error)
            {
                case "authorization_pending":
                    continue;
                case "slow_down":
                    interval += 5;
                    continue;
                case "expired_token":
                    throw new GitHubException("Код входа истёк. Запустите вход через GitHub заново.");
                case "access_denied":
                    throw new GitHubException("Вход через GitHub отклонён.");
                case "device_flow_disabled":
                    throw new GitHubException("В GitHub OAuth App отключён Device Flow. Включите «Enable Device Flow» в настройках приложения.");
                default:
                    throw new GitHubException(string.IsNullOrWhiteSpace(error)
                        ? "GitHub не выдал токен доступа."
                        : $"GitHub: {error}");
            }
        }

        throw new GitHubException("Время ожидания входа через GitHub истекло. Попробуйте снова.");
    }

    private async Task<string> GetLoginAsync(string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Api + "/user");
        AddGitHubHeaders(request, token);
        using var timeout = Net.Timeout(TimeSpan.FromSeconds(25), ct);
        using var response = await Net.Client.SendAsync(request, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new GitHubException("Не удалось получить данные пользователя GitHub: " + ExtractError(body, response.StatusCode));
        var user = JsonSerializer.Deserialize<GitHubUser>(body, JsonFile.Options);
        if (string.IsNullOrWhiteSpace(user?.Login))
            throw new GitHubException("GitHub не вернул логин пользователя.");
        return user.Login;
    }

    private async Task SaveSessionAsync(GitHubSession? session)
    {
        await _sessionGate.WaitAsync();
        try
        {
            Session = session;
            if (session is null)
            {
                try { if (File.Exists(_paths.GitHubFile)) File.Delete(_paths.GitHubFile); } catch { /* ignored */ }
            }
            else
            {
                await JsonFile.WriteAsync(_paths.GitHubFile, session);
            }
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public Task SignOutAsync() => SaveSessionAsync(null);

    /// <summary>
    /// Публикует PNG в каталог: создаёт ветку в форке (или в самом репозитории, если он ваш),
    /// коммитит файл и catalog.json, открывает Pull Request. Возвращает ссылку на PR.
    /// </summary>
    public async Task<string> PublishAsync(
        bool isCape, byte[] png, string name, string model, IReadOnlyList<string> tags,
        Action<string>? status = null, string? targetBranch = null, string? repoOverride = null,
        string? playerName = null, CancellationToken ct = default)
    {
        var session = Session ?? throw new GitHubException("Сначала войдите через GitHub на странице «Каталог скинов».");
        var repoSetting = string.IsNullOrWhiteSpace(repoOverride)
            ? _settings.Current.GitHubRepo.Trim().Trim('/')
            : repoOverride!.Trim().Trim('/');
        var parts = repoSetting.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
            throw new GitHubException("Не указан репозиторий каталога. В настройках укажите GitHub-репозиторий в формате «владелец/репозиторий».");

        var upstreamOwner = parts[0];
        var repoName = parts[1];
        var token = session.AccessToken;
        var login = session.Login;
        var kind = isCape ? "cape" : "skin";
        var folder = isCape ? "capes" : "skins";

        status?.Invoke("Проверяем репозиторий каталога…");
        var (repoStatus, repoBody) = await SendAsync(HttpMethod.Get, $"{Api}/repos/{upstreamOwner}/{repoName}", token, null, ct);
        if (repoStatus == HttpStatusCode.NotFound)
            throw new GitHubException($"Репозиторий {upstreamOwner}/{repoName} не найден. Проверьте настройку «GitHub-репозиторий каталога».");
        if (!IsSuccess(repoStatus)) throw new GitHubException("GitHub: " + ExtractError(repoBody, repoStatus));
        var upstreamInfo = ParseObject(repoBody);
        var baseBranch = string.IsNullOrWhiteSpace(targetBranch)
            ? GetString(upstreamInfo, "default_branch") ?? "main"
            : targetBranch!.Trim();
        var isOwnRepo = string.Equals(upstreamOwner, login, StringComparison.OrdinalIgnoreCase);

        string workOwner;
        string workRepo;
        if (isOwnRepo)
        {
            workOwner = upstreamOwner;
            workRepo = repoName;
        }
        else
        {
            workOwner = login;
            workRepo = repoName;
            status?.Invoke("Готовим ваш форк репозитория…");
            var (forkStatus, forkBody) = await SendAsync(HttpMethod.Get, $"{Api}/repos/{workOwner}/{workRepo}", token, null, ct);
            if (forkStatus == HttpStatusCode.NotFound)
            {
                var (created, createBody) = await SendAsync(HttpMethod.Post, $"{Api}/repos/{upstreamOwner}/{repoName}/forks", token, new { }, ct);
                if (!IsSuccess(created) && created != HttpStatusCode.Accepted)
                    throw new GitHubException("Не удалось создать форк: " + ExtractError(createBody, created));
            }
            else if (!IsSuccess(forkStatus))
            {
                throw new GitHubException("GitHub: " + ExtractError(forkBody, forkStatus));
            }
            else
            {
                var forkInfo = ParseObject(forkBody);
                // Форк мог быть создан давно и отстать от исходного репозитория — синхронизируем ветку.
                status?.Invoke("Обновляем форк…");
                try
                {
                    await SendAsync(HttpMethod.Post,
                        $"{Api}/repos/{workOwner}/{workRepo}/merge-upstream", token,
                        new { branch = baseBranch }, ct);
                }
                catch { /* не критично: PR всё равно можно открыть */ }
                _ = forkInfo;
            }

            // Форк создаётся асинхронно: ждём, пока он появится и будет доступен.
            var ready = false;
            for (var attempt = 0; attempt < 20; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(TimeSpan.FromSeconds(attempt == 0 ? 1.5 : 2.5), ct);
                var (st, _) = await SendAsync(HttpMethod.Get, $"{Api}/repos/{workOwner}/{workRepo}", token, null, ct);
                if (IsSuccess(st)) { ready = true; break; }
            }
            if (!ready) throw new GitHubException("Форк ещё не готов. Подождите немного и попробуйте опубликовать снова.");
        }

        status?.Invoke("Читаем текущий каталог…");
        var catalog = new SkinCatalog();
        string? catalogSha = null;
        var (forkRepoStatus, forkRepoBody) = await SendAsync(HttpMethod.Get, $"{Api}/repos/{workOwner}/{workRepo}", token, null, ct);
        if (IsSuccess(forkRepoStatus) && string.IsNullOrWhiteSpace(targetBranch))
            baseBranch = GetString(ParseObject(forkRepoBody), "default_branch") ?? baseBranch;

        var (catStatus, catBody) = await SendAsync(HttpMethod.Get,
            $"{Api}/repos/{workOwner}/{workRepo}/contents/catalog.json?ref={Uri.EscapeDataString(baseBranch)}", token, null, ct);
        if (IsSuccess(catStatus))
        {
            var obj = ParseObject(catBody);
            catalogSha = GetString(obj, "sha");
            var base64 = GetString(obj, "content");
            if (!string.IsNullOrWhiteSpace(base64))
            {
                try
                {
                    var text = Encoding.UTF8.GetString(Convert.FromBase64String(base64.Replace("\n", "").Replace("\r", "")));
                    var parsed = JsonSerializer.Deserialize<SkinCatalog>(text, JsonFile.Options);
                    if (parsed is not null) catalog = parsed;
                }
                catch { catalog = new SkinCatalog(); }
            }
        }
        else if (catStatus != HttpStatusCode.NotFound)
        {
            throw new GitHubException("GitHub: " + ExtractError(catBody, catStatus));
        }
        catalog.Skins ??= new List<SkinCatalogSkin>();
        catalog.Capes ??= new List<SkinCatalogCape>();

        // Создаём ветку от свежего HEAD рабочего репозитория (после sync-upstream).
        var (refStatus, refBody) = await SendAsync(HttpMethod.Get,
            $"{Api}/repos/{workOwner}/{workRepo}/git/ref/heads/{Uri.EscapeDataString(baseBranch)}", token, null, ct);
        if (!IsSuccess(refStatus))
            throw new GitHubException("Не удалось прочитать ветку репозитория: " + ExtractError(refBody, refStatus));
        var refObject = ParseObject(refBody);
        var targetObjectJson = GetString(refObject, "object");
        var headSha = targetObjectJson is null ? null : GetString(ParseObject(targetObjectJson), "sha");
        if (string.IsNullOrWhiteSpace(headSha))
            throw new GitHubException("GitHub не вернул SHA ветки.");

        var branch = $"neko/{kind}/{Slugify(name, kind)}-{Guid.NewGuid().ToString("N")[..8]}";
        var (branchStatus, branchBody) = await SendAsync(HttpMethod.Post,
            $"{Api}/repos/{workOwner}/{workRepo}/git/refs", token,
            new { @ref = $"refs/heads/{branch}", sha = headSha }, ct);
        if (!IsSuccess(branchStatus) && branchStatus != HttpStatusCode.UnprocessableEntity)
            throw new GitHubException("Не удалось создать ветку: " + ExtractError(branchBody, branchStatus));

        // Если ветка всё же была создана в основном репозитории, перечитаем catalog.json уже из неё.
        if (!isOwnRepo)
        {
            var (bCatStatus, bCatBody) = await SendAsync(HttpMethod.Get,
                $"{Api}/repos/{workOwner}/{workRepo}/contents/catalog.json?ref={Uri.EscapeDataString(branch)}", token, null, ct);
            if (IsSuccess(bCatStatus))
            {
                var obj = ParseObject(bCatBody);
                catalogSha = GetString(obj, "sha");
                var base64 = GetString(obj, "content");
                if (!string.IsNullOrWhiteSpace(base64))
                {
                    try
                    {
                        var text = Encoding.UTF8.GetString(Convert.FromBase64String(base64.Replace("\n", "").Replace("\r", "")));
                        var parsed = JsonSerializer.Deserialize<SkinCatalog>(text, JsonFile.Options);
                        if (parsed is not null) catalog = parsed;
                    }
                    catch { /* оставляем то, что прочитали ранее */ }
                }
            }
        }

        var cleanName = string.IsNullOrWhiteSpace(name) ? (isCape ? "Плащ" : "Скин") : name.Trim();
        var id = MakeId(cleanName, kind, catalog.Skins.Select(s => s.Id).Concat(catalog.Capes.Select(c => c.Id)));
        var file = $"{folder}/{id}.png";
        var cleanTags = tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();

        if (isCape)
        {
            catalog.Capes.Add(new SkinCatalogCape
            {
                Id = id, Name = cleanName, Author = login, File = file, Tags = cleanTags
            });
        }
        else
        {
            catalog.Skins.Add(new SkinCatalogSkin
            {
                Id = id, Name = cleanName, Author = login, File = file,
                Model = string.Equals(model, "slim", StringComparison.OrdinalIgnoreCase) ? "slim" : "classic",
                Tags = cleanTags
            });
        }

        status?.Invoke("Загружаем файл в репозиторий…");
        var (pngStatus, pngBody) = await SendAsync(HttpMethod.Put,
            $"{Api}/repos/{workOwner}/{workRepo}/contents/{file}", token,
            new
            {
                message = $"Add {kind}: {cleanName}",
                content = Convert.ToBase64String(png),
                branch
            }, ct);
        if (!IsSuccess(pngStatus))
            throw new GitHubException("Не удалось загрузить файл: " + ExtractError(pngBody, pngStatus));

        status?.Invoke("Обновляем catalog.json…");
        var catalogJson = JsonSerializer.Serialize(catalog, JsonFile.Options);
        object catalogRequest = catalogSha is null
            ? new
            {
                message = $"Update catalog: add {kind} {cleanName}",
                content = Convert.ToBase64String(Encoding.UTF8.GetBytes(catalogJson)),
                branch
            }
            : new
            {
                message = $"Update catalog: add {kind} {cleanName}",
                content = Convert.ToBase64String(Encoding.UTF8.GetBytes(catalogJson)),
                sha = catalogSha,
                branch
            };
        var (updStatus, updBody) = await SendAsync(HttpMethod.Put,
            $"{Api}/repos/{workOwner}/{workRepo}/contents/catalog.json", token, catalogRequest, ct);
        if (!IsSuccess(updStatus))
            throw new GitHubException("Не удалось обновить catalog.json: " + ExtractError(updBody, updStatus));

        // SkinNeko: обновляем профиль игрока для CustomSkinLoader (csl/{ник}.json), чтобы скин/плащ был виден другим игрокам.
        if (!string.IsNullOrWhiteSpace(targetBranch))
        {
            try
            {
                status?.Invoke("Обновляем профиль игрока для CustomSkinLoader…");
                var nick = string.IsNullOrWhiteSpace(playerName) ? login : playerName!.Trim();
                var safeNick = new string(nick.Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-').Take(32).ToArray());
                if (safeNick.Length == 0) safeNick = login;
                var cslPath = $"csl/{Uri.EscapeDataString(safeNick)}.json";
                var rawBase = $"https://raw.githubusercontent.com/{upstreamOwner}/{repoName}/{Uri.EscapeDataString(baseBranch)}";
                string? cslSha = null;
                var cslText = "{}";
                var (cslGetStatus, cslGetBody) = await SendAsync(HttpMethod.Get,
                    $"{Api}/repos/{workOwner}/{workRepo}/contents/{cslPath}?ref={Uri.EscapeDataString(baseBranch)}", token, null, ct);
                if (IsSuccess(cslGetStatus))
                {
                    var obj = ParseObject(cslGetBody);
                    cslSha = GetString(obj, "sha");
                    var b64 = GetString(obj, "content");
                    if (!string.IsNullOrWhiteSpace(b64))
                        cslText = Encoding.UTF8.GetString(Convert.FromBase64String(b64.Replace("\n", "").Replace("\r", "")));
                }

                var profile = new Dictionary<string, JsonNode?>();
                try
                {
                    if (JsonNode.Parse(cslText) is JsonObject existingNode)
                        foreach (var pair in existingNode) profile[pair.Key] = pair.Value?.DeepClone();
                }
                catch { /* создаём профиль заново */ }
                var textures = profile.TryGetValue("textures", out var t) && t is JsonObject tex
                    ? tex
                    : new JsonObject();
                var texture = new JsonObject { ["url"] = $"{rawBase}/{file}" };
                if (!isCape)
                    texture["metadata"] = new JsonObject { ["model"] = string.Equals(model, "slim", StringComparison.OrdinalIgnoreCase) ? "slim" : "default" };
                textures[isCape ? "CAPE" : "SKIN"] = texture;
                profile["username"] = safeNick;
                profile["textures"] = textures;
                var cslJson = JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true });
                object cslRequest = cslSha is null
                    ? new
                    {
                        message = $"Update SkinNeko profile: {safeNick}",
                        content = Convert.ToBase64String(Encoding.UTF8.GetBytes(cslJson)),
                        branch
                    }
                    : new
                    {
                        message = $"Update SkinNeko profile: {safeNick}",
                        content = Convert.ToBase64String(Encoding.UTF8.GetBytes(cslJson)),
                        sha = cslSha,
                        branch
                    };
                await SendAsync(HttpMethod.Put, $"{Api}/repos/{workOwner}/{workRepo}/contents/{cslPath}", token, cslRequest, ct);
            }
            catch { /* профиль CustomSkinLoader не критичен для PR */ }
        }

        status?.Invoke("Открываем Pull Request…");
        var head = isOwnRepo ? branch : $"{login}:{branch}";
        var prBody = $"Добавлен {(isCape ? "плащ" : "скин")} **{cleanName}** через NekoCraft Launcher.\n\n" +
                     $"- Автор: @{login}\n- Модель: {(isCape ? "cape" : (string.Equals(model, "slim", StringComparison.OrdinalIgnoreCase) ? "slim" : "classic"))}\n" +
                     $"- Файл: `{file}`\n";
        var (prStatus, prResponse) = await SendAsync(HttpMethod.Post,
            $"{Api}/repos/{upstreamOwner}/{repoName}/pulls", token,
            new { title = $"Каталог: добавить {(isCape ? "плащ" : "скин")} «{cleanName}»", head, @base = baseBranch, body = prBody }, ct);
        if (!IsSuccess(prStatus))
            throw new GitHubException("Не удалось открыть Pull Request: " + ExtractError(prResponse, prStatus));

        var prUrl = GetString(ParseObject(prResponse), "html_url");
        return string.IsNullOrWhiteSpace(prUrl)
            ? $"https://github.com/{upstreamOwner}/{repoName}/pulls"
            : prUrl;
    }

    private static string Slugify(string name, string fallback)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(ch);
            else if (ch is ' ' or '-' or '_' && sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        if (slug.Length > 24) slug = slug[..24].Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? fallback + "-" + Guid.NewGuid().ToString("N")[..4] : slug;
    }

    private static string MakeId(string name, string kind, IEnumerable<string> existingIds)
    {
        var taken = new HashSet<string>(existingIds, StringComparer.OrdinalIgnoreCase);
        var slug = Slugify(name, kind);
        if (slug.StartsWith(kind + "-", StringComparison.OrdinalIgnoreCase) && slug.Length > kind.Length + 5)
            slug = slug[(kind.Length + 1)..];
        var id = $"{kind}-{slug}";
        var candidate = id;
        var n = 2;
        while (taken.Contains(candidate)) candidate = $"{id}-{n++}";
        return candidate;
    }

    private static void AddGitHubHeaders(HttpRequestMessage request, string token)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(
        HttpMethod method, string url, string token, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        AddGitHubHeaders(request, token);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonFile.Options), Encoding.UTF8, "application/json");
        }
        try
        {
            using var timeout = Net.Timeout(TimeSpan.FromSeconds(40), ct);
            using var response = await Net.Client.SendAsync(request, timeout.Token);
            var text = await response.Content.ReadAsStringAsync(timeout.Token);
            return (response.StatusCode, text);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new GitHubException("Не удалось связаться с GitHub: " + Fmt.WithoutCodes(ex.Message), ex);
        }
    }

    private static bool IsSuccess(HttpStatusCode status) => (int)status is >= 200 and < 300;

    private static JsonElement ParseObject(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new GitHubException("GitHub вернул неожиданный ответ.", ex);
        }
    }

    private static string? GetString(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string ExtractError(string body, HttpStatusCode status)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
            {
                var text = msg.GetString();
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
        }
        catch { /* not json */ }
        return $"ошибка {(int)status}";
    }
}
