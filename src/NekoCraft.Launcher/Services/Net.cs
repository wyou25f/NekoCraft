using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace NekoCraft.Launcher.Services;

public static class Net
{
    public static readonly HttpClient Client = Create();

    private static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            MaxConnectionsPerServer = 16
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(15)
        };
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NekoCraftLauncher", "0.1"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static CancellationTokenSource Timeout(TimeSpan time, CancellationToken ct = default)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(time);
        return cts;
    }

    public static async Task<string> GetStringAsync(string url, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = Timeout(timeout, ct);
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cts.Token);
    }

    public static async Task<byte[]> GetBytesAsync(string url, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = Timeout(timeout, ct);
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cts.Token);
    }
}

public static class HardwareInfo
{
    public static long GetTotalRamMb()
    {
        try
        {
            var status = new MemoryStatusEx();
            status.Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatusEx>();
            if (GlobalMemoryStatusEx(ref status))
                return (long)(status.TotalPhys / (1024 * 1024));
        }
        catch { /* ignored */ }
        return 8192;
    }

    public static int MaxMemoryMb
    {
        get
        {
            var total = (int)GetTotalRamMb();
            return Math.Max(2048, Math.Min(32768, total - 2048));
        }
    }

    public static int MinMemoryMb => 1024;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}
