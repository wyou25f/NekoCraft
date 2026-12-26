using System.Collections.ObjectModel;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class ServerService
{
    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    public ObservableCollection<ServerEntry> Servers { get; } = new();

    public ServerService(AppPaths paths) => _paths = paths;

    public async Task LoadAsync()
    {
        var list = await JsonFile.ReadAsync<List<ServerEntry>>(_paths.ServersFile);
        if (list is not { Count: > 0 })
        {
            AddSeed("Hypixel", "mc.hypixel.net");
            AddSeed("CubeCraft", "play.cubecraft.net");
            AddSeed("MineLand", "mc.mineland.net");
            await SaveAsync();
            return;
        }

        foreach (var server in list) Servers.Add(server);
    }

    private void AddSeed(string name, string address) => Servers.Add(new ServerEntry
    {
        Name = name,
        Address = address,
        AddedUtc = DateTime.UtcNow
    });

    public async Task AddAsync(ServerEntry server)
    {
        if (string.IsNullOrWhiteSpace(server.Id)) server.Id = Guid.NewGuid().ToString("N");
        Servers.Add(server);
        await SaveAsync();
    }

    public async Task RemoveAsync(ServerEntry server)
    {
        Servers.Remove(server);
        await SaveAsync();
    }

    public async Task SaveAsync()
    {
        await _saveGate.WaitAsync();
        try
        {
            await JsonFile.WriteAsync(_paths.ServersFile, Servers.ToList());
        }
        finally
        {
            _saveGate.Release();
        }
    }
}
