using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class ServerPingService
{
    private const int ProtocolVersion = 769;

    public async Task<ServerStatus> PingAsync(string address, CancellationToken ct = default)
    {
        var (host, port) = SplitAddress(address);
        var status = new ServerStatus();
        if (string.IsNullOrWhiteSpace(host))
        {
            status.State = ServerState.Offline;
            status.Error = "Некорректный адрес сервера";
            status.Motd = "Укажите адрес в формате play.example.net или host:port";
            return status;
        }

        var sw = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, port, timeout.Token);
            await using var stream = tcp.GetStream();
            stream.ReadTimeout = 5000;
            stream.WriteTimeout = 5000;

            await SendHandshakeAsync(stream, host, port, timeout.Token);
            await WritePacketAsync(stream, timeout.Token, packet =>
            {
                WriteVarInt(packet, 0x00);
            });

            var response = await ReadPacketAsync(stream, timeout.Token);
            var reader = new PacketReader(response);
            var packetId = reader.ReadVarInt();
            if (packetId != 0x00) throw new InvalidDataException("Сервер вернул неожиданный пакет.");
            var json = reader.ReadString();

            var payload = ParseJson(json);
            sw.Stop();

            status.State = ServerState.Online;
            status.Motd = StripLegacy(FlattenDescription(payload));
            status.Version = GetVersionName(payload);
            status.Latency = (int)Math.Min(999, Math.Max(1, sw.ElapsedMilliseconds));
            if (payload.TryGetProperty("players", out var players))
            {
                status.Online = GetInt(players, "online");
                status.Max = GetInt(players, "max");
            }
            if (payload.TryGetProperty("favicon", out var favicon) && favicon.ValueKind == JsonValueKind.String)
                status.Favicon = ImageCacheService.DecodeBase64Png(favicon.GetString());

            try
            {
                await WritePacketAsync(stream, timeout.Token, packet =>
                {
                    WriteVarInt(packet, 0x01);
                    var ping = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    if (BitConverter.IsLittleEndian) Array.Reverse(ping);
                    packet.Write(ping);
                });
                await ReadPacketAsync(stream, timeout.Token);
            }
            catch { /* пинг-пакет необязателен */ }

            return status;
        }
        catch (OperationCanceledException)
        {
            status.State = ServerState.Offline;
            status.Error = "Сервер не ответил за 5 секунд";
            status.Motd = "Проверьте адрес и доступность сервера";
            return status;
        }
        catch (Exception ex)
        {
            status.State = ServerState.Offline;
            status.Error = ex.Message;
            status.Motd = "Не удалось получить статус сервера";
            return status;
        }
    }

    private static async Task SendHandshakeAsync(Stream stream, string host, int port, CancellationToken ct)
    {
        await WritePacketAsync(stream, ct, packet =>
        {
            WriteVarInt(packet, 0x00);
            WriteVarInt(packet, ProtocolVersion);
            WriteString(packet, host);
            packet.WriteByte((byte)(port >> 8));
            packet.WriteByte((byte)(port & 0xFF));
            WriteVarInt(packet, 1);
        });
    }

    private static async Task WritePacketAsync(Stream stream, CancellationToken ct, Action<MemoryStream> writePayload)
    {
        using var payload = new MemoryStream();
        writePayload(payload);
        using var packet = new MemoryStream();
        WriteVarInt(packet, (int)payload.Length);
        payload.Position = 0;
        await payload.CopyToAsync(packet, ct);
        var bytes = packet.ToArray();
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task<byte[]> ReadPacketAsync(Stream stream, CancellationToken ct)
    {
        var length = await ReadVarIntAsync(stream, ct);
        if (length <= 0 || length > 2_500_000) throw new InvalidDataException("Неверная длина пакета.");
        var buffer = new byte[length];
        var read = 0;
        while (read < length)
        {
            var chunk = await stream.ReadAsync(buffer.AsMemory(read, length - read), ct);
            if (chunk <= 0) throw new EndOfStreamException("Сервер закрыл соединение.");
            read += chunk;
        }
        return buffer;
    }

    private static async Task<int> ReadVarIntAsync(Stream stream, CancellationToken ct)
    {
        var numRead = 0;
        var result = 0;
        byte[] one = new byte[1];
        do
        {
            var read = await stream.ReadAsync(one.AsMemory(0, 1), ct);
            if (read <= 0) throw new EndOfStreamException();
            var value = one[0];
            result |= (value & 0x7F) << (7 * numRead);
            numRead++;
            if (numRead > 5) throw new InvalidDataException("VarInt слишком длинный.");
        } while ((one[0] & 0x80) != 0);
        return result;
    }

    private static void WriteVarInt(Stream stream, int value)
    {
        var unsigned = (uint)value;
        do
        {
            var temp = (byte)(unsigned & 0x7F);
            unsigned >>= 7;
            if (unsigned != 0) temp |= 0x80;
            stream.WriteByte(temp);
        } while (unsigned != 0);
    }

    private static void WriteString(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteVarInt(stream, bytes.Length);
        stream.Write(bytes);
    }

    private static (string Host, int Port) SplitAddress(string address)
    {
        address = (address ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(address)) return (string.Empty, 25565);
        var colon = address.LastIndexOf(':');
        if (colon > 0 && address.Count(c => c == ':') == 1)
        {
            var host = address[..colon].Trim();
            if (int.TryParse(address[(colon + 1)..], out var port) && port is > 0 and <= 65535)
                return (host, port);
        }
        var bracket = address.IndexOf(']');
        if (address.StartsWith('[') && bracket > 0)
            return (address[1..bracket], 25565);
        return (address, 25565);
    }

    private static JsonElement ParseJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string FlattenDescription(JsonElement root)
    {
        if (!root.TryGetProperty("description", out var description)) return "Minecraft-сервер";
        return Flatten(description);
    }

    private static string Flatten(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                return element.GetString() ?? string.Empty;
            case JsonValueKind.Array:
                return string.Join("", element.EnumerateArray().Select(Flatten));
            case JsonValueKind.Object:
                var text = new StringBuilder();
                if (element.TryGetProperty("text", out var t)) text.Append(Flatten(t));
                if (element.TryGetProperty("translate", out _) && element.TryGetProperty("with", out var with))
                    text.Append(string.Join(" ", with.EnumerateArray().Select(Flatten)));
                if (element.TryGetProperty("extra", out var extra))
                    text.Append(Flatten(extra));
                return text.ToString();
            default:
                return string.Empty;
        }
    }

    private static string StripLegacy(string value)
    {
        var clean = Fmt.WithoutCodes(value).Replace("\n", " ").Trim();
        return string.IsNullOrWhiteSpace(clean) ? "Minecraft-сервер" : clean;
    }

    private static string GetVersionName(JsonElement payload)
    {
        if (payload.TryGetProperty("version", out var version))
        {
            var name = version.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        return "Minecraft";
    }

    private static int GetInt(JsonElement element, string property)
        => element.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    private sealed class PacketReader
    {
        private readonly byte[] _data;
        private int _offset;
        public PacketReader(byte[] data) { _data = data; _offset = 0; }
        public int ReadVarInt()
        {
            var result = 0;
            var shift = 0;
            while (true)
            {
                if (_offset >= _data.Length) throw new EndOfStreamException();
                var b = _data[_offset++];
                result |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (shift > 35) throw new InvalidDataException();
            }
            return result;
        }
        public string ReadString()
        {
            var length = ReadVarInt();
            if (length < 0 || _offset + length > _data.Length) throw new InvalidDataException();
            var s = Encoding.UTF8.GetString(_data, _offset, length);
            _offset += length;
            return s;
        }
    }
}
