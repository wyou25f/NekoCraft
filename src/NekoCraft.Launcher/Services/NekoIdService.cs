using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>
/// NekoID — профиль лаунчера, объединяющий три способа входа:
/// 1) NekoID + пароль (локально, PBKDF2), 2) GitHub (Device Flow), 3) Microsoft (Device Flow).
/// Привязанные GitHub/Microsoft аккаунты можно объединять в один NekoID; режим определяет ветку SkinNeko.
/// </summary>
public sealed class NekoIdService
{
    private const int Pbkdf2Iterations = 120_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    private readonly AppPaths _paths;
    private readonly GitHubService _gitHub;
    private readonly AccountService _accounts;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ObservableCollection<NekoIdAccount> Accounts { get; } = new();
    public NekoIdAccount? Active { get; private set; }
    public event EventHandler? Changed;

    public NekoIdService(AppPaths paths, GitHubService gitHub, AccountService accounts)
    {
        _paths = paths;
        _gitHub = gitHub;
        _accounts = accounts;
        _gitHub.SessionChanged += OnGitHubSessionChanged;
        _accounts.Changed += OnAccountsChanged;
    }

    private void OnGitHubSessionChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);
    private void OnAccountsChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    public async Task LoadAsync()
    {
        await _gate.WaitAsync();
        try
        {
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
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveAsync()
    {
        var state = new NekoIdState
        {
            ActiveId = Active?.Id,
            Accounts = Accounts.Select(Clone).ToList()
        };
        await JsonFile.WriteAsync(_paths.NekoIdFile, state);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static NekoIdAccount Clone(NekoIdAccount a) => new()
    {
        Id = a.Id,
        Nick = a.Nick,
        Mode = a.Mode,
        PasswordSalt = a.PasswordSalt,
        PasswordHash = a.PasswordHash,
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

    private static byte[] DeriveHash(string saltHex, string password)
    {
        var salt = Convert.FromHexString(saltHex);
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, HashBytes);
    }

    private static string HashPassword(string password, out string saltHex)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        saltHex = Convert.ToHexString(salt);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, HashBytes);
        return Convert.ToHexString(hash);
    }

    private static bool VerifyPassword(NekoIdAccount account, string password)
    {
        if (!account.HasPassword) return false;
        try
        {
            var expected = Convert.FromHexString(account.PasswordHash!);
            var actual = DeriveHash(account.PasswordSalt!, password);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Создаёт новый NekoID с паролем и сразу делает его активным.</summary>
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
            if (Accounts.Any(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"NekoID «{id}» уже зарегистрирован на этом компьютере.");
            var account = new NekoIdAccount
            {
                Id = id,
                Nick = nick,
                Mode = mode,
                PasswordHash = HashPassword(password, out var salt),
                PasswordSalt = salt,
                CreatedUtc = DateTime.UtcNow
            };
            Accounts.Add(account);
            Active = account;
            await SaveAsync();
            return account;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Вход по NekoID и паролю.</summary>
    public async Task<NekoIdAccount> SignInAsync(string id, string password)
    {
        id = (id ?? string.Empty).Trim();
        if (id.Length == 0) throw new InvalidOperationException("Введите NekoID.");
        if (string.IsNullOrEmpty(password)) throw new InvalidOperationException("Введите пароль NekoID.");

        await _gate.WaitAsync();
        try
        {
            var account = Accounts.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase))
                          ?? throw new InvalidOperationException($"NekoID «{id}» не найден на этом компьютере. Зарегистрируйте его или войдите через GitHub/Microsoft.");
            if (!account.HasPassword)
                throw new InvalidOperationException($"У NekoID «{account.Id}» нет пароля — войдите через GitHub или Microsoft.");
            if (!VerifyPassword(account, password))
                throw new InvalidOperationException("Неверный пароль NekoID.");
            Active = account;
            await SaveAsync();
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
                await SaveAsync();
                return Active;
            }

            var existing = Accounts.FirstOrDefault(a => a.HasGitHub &&
                string.Equals(a.GitHubLogin, githubLogin, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                Active = existing;
                await SaveAsync();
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
            await SaveAsync();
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
                await SaveAsync();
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
                await SaveAsync();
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
            await SaveAsync();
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
            account.Nick = nick;
            await SaveAsync();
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
            await SaveAsync();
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
            await SaveAsync();
        }
        finally { _gate.Release(); }
    }

    public async Task SignOutAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Active = null;
            await SaveAsync();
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
