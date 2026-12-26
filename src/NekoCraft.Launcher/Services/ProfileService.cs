using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed record SkinInspection(int Width, int Height, bool IsSlim, bool IsLegacy);

public sealed record SkinDownloadResult(string RequestedName, string ResolvedName, string Uuid, int SlotIndex);

public sealed class SkinException : Exception
{
    public SkinException(string message) : base(message) { }
    public SkinException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Офлайн-профиль и локальная библиотека скинов. Без поддельных онлайн-статусов.</summary>
public sealed class ProfileService
{
    private readonly AppPaths _paths;
    private readonly SettingsService _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ProfileState State { get; private set; } = new();

    public event EventHandler? Changed;

    public ProfileService(AppPaths paths, SettingsService settings)
    {
        _paths = paths;
        _settings = settings;
    }

    public async Task LoadAsync()
    {
        var loaded = await JsonFile.ReadAsync<ProfileState>(_paths.ProfileFile);
        State = loaded ?? new ProfileState();
        State.Slots ??= new List<SkinSlot>();
        while (State.Slots.Count < 2) State.Slots.Add(new SkinSlot());
        if (State.Slots.Count > 2) State.Slots.RemoveRange(2, State.Slots.Count - 2);

        // Ник из настроек — главный: именно его получает Minecraft при запуске.
        var settingsNick = _settings.Current.Nickname;
        if (!string.IsNullOrWhiteSpace(settingsNick)) State.Nickname = settingsNick.Trim();
        if (string.IsNullOrWhiteSpace(State.Nickname)) State.Nickname = "Steve";

        // Microsoft-вход в этой сборке не реализован; не показываем несуществующий аккаунт.
        State.AccountKind = ProfileAccounts.Offline;
        State.ActiveSlot = State.ActiveSlot is 1 or 2 ? State.ActiveSlot : 1;

        var changed = false;
        foreach (var slot in State.Slots)
        {
            if (!string.IsNullOrWhiteSpace(slot.FilePath) && !File.Exists(slot.FilePath))
            {
                slot.FilePath = null;
                changed = true;
            }
            slot.RaiseFileState();
        }
        if (!string.IsNullOrWhiteSpace(State.CapePath) && !File.Exists(State.CapePath))
        {
            State.CapePath = null;
            State.CapeName = string.Empty;
            State.CapeSource = string.Empty;
            State.CapeAddedUtc = null;
            changed = true;
        }
        if (changed) await SaveAsync();
    }

    public SkinSlot Slot(int index) => State.Slots[Math.Clamp(index, 0, State.Slots.Count - 1)];

    public int ActiveSlotIndex => Math.Clamp(State.ActiveSlot, 1, 2) - 1;

    public SkinSlot? ActiveSlot => State.Slots.Count > ActiveSlotIndex ? State.Slots[ActiveSlotIndex] : null;

    public async Task SetNicknameAsync(string nickname)
    {
        var clean = (nickname ?? string.Empty).Trim();
        if (!IsValidNickname(clean))
            throw new SkinException("Ник: 3–16 символов, только латиница, цифры и подчёркивание.");

        _settings.Current.Nickname = clean;
        State.Nickname = clean;
        await _settings.SaveAsync();
        await SaveAsync();
    }

    public static bool IsValidNickname(string? nickname)
        => nickname is { Length: >= 3 and <= 16 }
           && nickname.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    public async Task<SkinInspection> ImportSkinAsync(string sourcePath, int slotIndex, string sourceLabel = "Импорт")
    {
        if (!File.Exists(sourcePath)) throw new SkinException("Файл скина не найден.");
        var bytes = await File.ReadAllBytesAsync(sourcePath);
        return await ImportSkinBytesAsync(bytes, Path.GetFileNameWithoutExtension(sourcePath), slotIndex, sourceLabel);
    }

    /// <summary>Импортирует PNG-скин из памяти (файл, скачанный из каталога) в слот.</summary>
    public async Task<SkinInspection> ImportSkinBytesAsync(
        byte[] bytes, string displayName, int slotIndex, string sourceLabel, string? model = null)
    {
        var inspection = InspectSkin(bytes);
        slotIndex = Math.Clamp(slotIndex, 0, State.Slots.Count - 1);
        var slot = Slot(slotIndex);
        var directory = _paths.SkinsRoot;
        Directory.CreateDirectory(directory);
        var fileName = $"skin-slot{slotIndex + 1}-{Guid.NewGuid():N}.png";
        var target = Path.Combine(directory, fileName);
        await File.WriteAllBytesAsync(target, bytes);

        var slim = model?.Trim().ToLowerInvariant() switch
        {
            "slim" => true,
            "classic" => false,
            _ => inspection.IsSlim
        };

        var oldPath = slot.FilePath;
        slot.FilePath = target;
        slot.DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Скин" : displayName.Trim();
        slot.IsSlim = slim;
        slot.Source = sourceLabel;
        slot.AddedUtc = DateTime.UtcNow;
        slot.RaiseFileState();
        State.ActiveSlot = slotIndex + 1;
        await SaveAsync();

        if (!string.IsNullOrWhiteSpace(oldPath) && !string.Equals(oldPath, target, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(oldPath); } catch { /* старый файл не критичен */ }
        }

        return inspection;
    }

    public async Task ImportCapeAsync(string sourcePath, string sourceLabel = "Импорт")
    {
        if (!File.Exists(sourcePath)) throw new SkinException("Файл плаща не найден.");
        var bytes = await File.ReadAllBytesAsync(sourcePath);
        await ImportCapeBytesAsync(bytes, Path.GetFileNameWithoutExtension(sourcePath), sourceLabel);
    }

    /// <summary>Сохраняет локальный плащ (PNG). Виден в лаунчере; в игре — только через мод или официальный плащ.</summary>
    public async Task ImportCapeBytesAsync(byte[] bytes, string displayName, string sourceLabel)
    {
        var bitmap = DecodeImage(bytes) ?? throw new SkinException("Это не PNG-плащ: файл не читается как изображение.");
        if (bitmap.PixelWidth < 10 || bitmap.PixelHeight < 16 || bitmap.PixelWidth > 4096 || bitmap.PixelHeight > 4096)
            throw new SkinException($"Неподходящий размер {bitmap.PixelWidth}×{bitmap.PixelHeight}. Нужен плащ 64×32, 22×17 или HD-версия.");

        Directory.CreateDirectory(_paths.CapesRoot);
        var target = Path.Combine(_paths.CapesRoot, $"cape-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(target, bytes);

        var oldPath = State.CapePath;
        State.CapePath = target;
        State.CapeName = string.IsNullOrWhiteSpace(displayName) ? "Плащ" : displayName.Trim();
        State.CapeSource = sourceLabel;
        State.CapeAddedUtc = DateTime.UtcNow;
        await SaveAsync();

        if (!string.IsNullOrWhiteSpace(oldPath) && !string.Equals(oldPath, target, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(oldPath); } catch { /* старый файл не критичен */ }
        }
    }

    public async Task DeleteCapeAsync()
    {
        var path = State.CapePath;
        State.CapePath = null;
        State.CapeName = string.Empty;
        State.CapeSource = string.Empty;
        State.CapeAddedUtc = null;
        await SaveAsync();
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try { File.Delete(path); } catch { /* файл мог быть занят просмотром */ }
        }
    }

    public static BitmapSource? LoadBitmap(byte[] bytes) => DecodeImage(bytes);

    private static BitmapSource? DecodeImage(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Вырезает заднюю сторону плаща из текстуры 64×32 (или HD-кратности).</summary>
    public static BitmapSource? MakeCapePreview(BitmapSource? texture)
    {
        if (texture is null) return null;
        try
        {
            var width = texture.PixelWidth;
            var height = texture.PixelHeight;
            if (width == 64 || width == 128 || width == 256)
            {
                var factor = width / 64;
                var rect = new Int32Rect(1 * factor, 1 * factor, 10 * factor, 16 * factor);
                var cropped = new CroppedBitmap(texture, rect);
                cropped.Freeze();
                return cropped;
            }
            return texture;
        }
        catch
        {
            return texture;
        }
    }

    public async Task<SkinDownloadResult> DownloadSkinAsync(string nickname, int slotIndex, CancellationToken ct = default)
    {
        var clean = (nickname ?? string.Empty).Trim();
        if (!IsValidNickname(clean))
            throw new SkinException("Для поиска на NameMC нужен ник из 3–16 латинских символов.");

        var lookupUrl = "https://api.mojang.com/users/profiles/minecraft/" + Uri.EscapeDataString(clean);
        string json;
        try
        {
            using var response = await Net.Client.GetAsync(lookupUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound)
                throw new SkinException($"Ник «{clean}» не найден среди аккаунтов Minecraft. Проверьте написание.");
            response.EnsureSuccessStatusCode();
            json = await response.Content.ReadAsStringAsync(ct);
        }
        catch (SkinException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new SkinException("Не удалось проверить ник в Minecraft API: " + Fmt.WithoutCodes(ex.Message), ex);
        }

        string? uuid;
        string? resolvedName;
        try
        {
            using var doc = JsonDocument.Parse(json);
            uuid = doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
            resolvedName = doc.RootElement.TryGetProperty("name", out var name) ? name.GetString() : null;
        }
        catch (JsonException ex)
        {
            throw new SkinException("Minecraft API вернул неожиданный ответ.", ex);
        }
        if (string.IsNullOrWhiteSpace(uuid))
            throw new SkinException($"Ник «{clean}» не найден среди аккаунтов Minecraft.");

        var sources = new[]
        {
            $"https://crafatar.com/skins/{uuid}",
            $"https://mc-heads.net/skin/{uuid}"
        };

        Exception? lastError = null;
        foreach (var url in sources)
        {
            try
            {
                using var timeout = Net.Timeout(TimeSpan.FromSeconds(22), ct);
                using var response = await Net.Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (!response.IsSuccessStatusCode)
                {
                    lastError = new HttpRequestException($"HTTP {(int)response.StatusCode}");
                    continue;
                }
                var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
                var inspection = InspectSkin(bytes);
                var temp = Path.Combine(Path.GetTempPath(), "NekoCraft", "skin-" + Guid.NewGuid().ToString("N") + ".png");
                Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
                try
                {
                    await File.WriteAllBytesAsync(temp, bytes, ct);
                    await ImportSkinAsync(temp, slotIndex, "NameMC");
                }
                finally
                {
                    try { File.Delete(temp); } catch { /* ignored */ }
                }
                if (inspection.IsLegacy)
                    _ = inspection; // формат сохранён как есть, Minecraft сам понимает legacy-скины
                return new SkinDownloadResult(clean, resolvedName ?? clean, uuid, slotIndex + 1);
            }
            catch (OperationCanceledException) { throw; }
            catch (SkinException) { throw; }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        throw new SkinException(
            "Ник найден, но не удалось скачать PNG скина. " + Fmt.WithoutCodes(lastError?.Message ?? ""), 
            lastError ?? new HttpRequestException("Нет ответа"));
    }

    public async Task ActivateSlotAsync(int slotIndex)
    {
        State.ActiveSlot = Math.Clamp(slotIndex, 0, 1) + 1;
        await SaveAsync();
    }

    public async Task SetSlimAsync(int slotIndex, bool slim)
    {
        var slot = Slot(slotIndex);
        if (!slot.HasSkin) throw new SkinException("Сначала добавьте скин в слот.");
        slot.IsSlim = slim;
        await SaveAsync();
    }

    public async Task DeleteSlotAsync(int slotIndex)
    {
        var slot = Slot(slotIndex);
        var path = slot.FilePath;
        slot.FilePath = null;
        slot.DisplayName = string.Empty;
        slot.Source = "Импорт";
        slot.AddedUtc = null;
        slot.RaiseFileState();
        await SaveAsync();
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try { File.Delete(path); } catch { /* файл мог быть занят просмотром */ }
        }
    }

    public Task SaveAsync() => SaveCoreAsync();

    private async Task SaveCoreAsync()
    {
        await _gate.WaitAsync();
        try
        {
            State.Nickname = string.IsNullOrWhiteSpace(_settings.Current.Nickname)
                ? State.Nickname
                : _settings.Current.Nickname.Trim();
            await JsonFile.WriteAsync(_paths.ProfileFile, State);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    public static BitmapSource? LoadBitmap(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch
        {
            return null;
        }
    }

    public static SkinInspection InspectSkin(byte[] bytes)
    {
        if (bytes.Length == 0) throw new SkinException("Файл скина пуст.");
        BitmapSource frame;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            frame = decoder.Frames[0];
        }
        catch (Exception ex)
        {
            throw new SkinException("Это не PNG-скин Minecraft: файл не читается как изображение.", ex);
        }

        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (width < 64 || width % 64 != 0 || height < 32)
            throw new SkinException($"Неподходящий размер {width}×{height}. Нужен скин 64×64, 64×32 или их HD-версия.");
        if (height != width && height != width / 2)
            throw new SkinException($"Неподходящий размер {width}×{height}. У скина должно быть квадратное полотно или половина высоты.");

        var factor = width / 64;
        var isLegacy = height == width / 2;
        var isSlim = !isLegacy && DetectSlim(frame, factor);
        return new SkinInspection(width, height, isSlim, isLegacy);
    }

    private static bool DetectSlim(BitmapSource frame, int factor)
    {
        try
        {
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            var width = converted.PixelWidth;
            var height = converted.PixelHeight;
            var stride = width * 4;
            var pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);

            var armOpaque = false;
            var edgeClear = true;
            for (var y = 20 * factor; y < 32 * factor; y++)
            {
                for (var x = 44 * factor; x < 47 * factor; x++)
                {
                    if (pixels[y * stride + x * 4 + 3] > 8) armOpaque = true;
                }
                for (var x = 47 * factor; x < 48 * factor; x++)
                {
                    if (pixels[y * stride + x * 4 + 3] > 8) edgeClear = false;
                }
            }
            return armOpaque && edgeClear;
        }
        catch
        {
            return false;
        }
    }
}
