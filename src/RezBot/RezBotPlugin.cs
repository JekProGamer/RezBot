using System.Net;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace RezBot;

public sealed class RezBotPlugin : BasePlugin
{
    public override string ModuleName => "RezBot";
    public override string ModuleVersion => "0.1.0";
    public override string ModuleAuthor => "JekProGamer";
    public override string ModuleDescription => "Exact-IP connection limit and temporary abuse blocks";

    private readonly Dictionary<int, string> _pendingIps = new();
    private readonly Dictionary<int, string> _connectedIps = new();
    private readonly Dictionary<string, DateTimeOffset> _blockedIps = new(StringComparer.Ordinal);
    private readonly HashSet<string> _allowedIps = new(StringComparer.Ordinal);
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private Config _config = new();
    private string ConfigPath => Path.Combine(ModuleDirectory, "config.json");
    private string StatePath => Path.Combine(ModuleDirectory, "blocked-ips.json");

    public override void Load(bool hotReload)
    {
        Directory.CreateDirectory(ModuleDirectory);
        LoadConfig();
        LoadState();

        RegisterListener<Listeners.OnClientConnect>(OnClientConnect);
        RegisterListener<Listeners.OnClientConnected>(OnClientConnected);
        RegisterListener<Listeners.OnClientDisconnectPost>(OnClientDisconnect);

        Logger.LogInformation("RezBot loaded. Exact IP limit: {Limit}; temporary block: {Minutes} minutes.",
            _config.MaxPlayersPerIp, _config.BlockMinutes);
    }

    private void OnClientConnect(int slot, string name, string ipAddress)
    {
        var ip = NormalizeIp(ipAddress);
        if (ip.Length == 0) return;

        _pendingIps[slot] = ip;
        CleanupExpiredBlocks();

        if (IsExempt(ip)) return;
        if (_blockedIps.TryGetValue(ip, out var until) && until > DateTimeOffset.UtcNow)
        {
            Logger.LogWarning("Blocked IP attempted to reconnect: {IP} ({Name}), block until {Until}.", ip, name, until);
        }
    }

    private void OnClientConnected(int slot)
    {
        if (!_pendingIps.TryGetValue(slot, out var ip)) return;
        _pendingIps.Remove(slot);

        if (IsExempt(ip)) { _connectedIps[slot] = ip; return; }

        if (_blockedIps.TryGetValue(ip, out var blockedUntil) && blockedUntil > DateTimeOffset.UtcNow)
        {
            KickSlot(slot, $"RezBot: IP temporarily blocked until {blockedUntil.LocalDateTime:HH:mm:ss}");
            return;
        }

        var sameIpSlots = _connectedIps.Where(x => x.Value == ip).Select(x => x.Key).ToList();
        if (sameIpSlots.Count >= _config.MaxPlayersPerIp)
        {
            _blockedIps[ip] = DateTimeOffset.UtcNow.AddMinutes(_config.BlockMinutes);
            SaveState();
            Logger.LogWarning("IP {IP} exceeded the {Limit}-player limit. New connection rejected; block for {Minutes} minutes.",
                ip, _config.MaxPlayersPerIp, _config.BlockMinutes);
            KickSlot(slot, $"RezBot: maximum {_config.MaxPlayersPerIp} players per IP. IP blocked for {_config.BlockMinutes} minutes.");
            return;
        }

        _connectedIps[slot] = ip;
    }

    private void OnClientDisconnect(int slot)
    {
        _pendingIps.Remove(slot);
        _connectedIps.Remove(slot);
    }

    private void KickSlot(int slot, string reason)
    {
        var player = Utilities.GetPlayerFromSlot(slot);
        if (player is { IsValid: true })
            player.Disconnect(reason);
    }

    private bool IsExempt(string ip) => _config.EnableIpAllowlist && _allowedIps.Contains(ip);

    private static string NormalizeIp(string raw)
    {
        var value = raw.Trim();
        if (value.Length == 0) return string.Empty;

        if (value.StartsWith("[", StringComparison.Ordinal) && value.Contains(']'))
            value = value[1..value.IndexOf(']')];
        else if (IPAddress.TryParse(value, out _))
            return value;
        else
        {
            var colon = value.LastIndexOf(':');
            if (colon > 0) value = value[..colon];
        }

        return IPAddress.TryParse(value, out var address) ? address.ToString() : string.Empty;
    }

    private void CleanupExpiredBlocks()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var ip in _blockedIps.Where(x => x.Value <= now).Select(x => x.Key).ToList())
            _blockedIps.Remove(ip);
        SaveState();
    }

    private void LoadConfig()
    {
        if (!File.Exists(ConfigPath))
        {
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(_config, _jsonOptions));
            return;
        }

        _config = JsonSerializer.Deserialize<Config>(File.ReadAllText(ConfigPath)) ?? new Config();
        _config.MaxPlayersPerIp = Math.Clamp(_config.MaxPlayersPerIp, 1, 10);
        _config.BlockMinutes = Math.Clamp(_config.BlockMinutes, 1, 1440);
        foreach (var raw in _config.AllowedIps)
        {
            var ip = NormalizeIp(raw);
            if (ip.Length > 0) _allowedIps.Add(ip);
        }
    }

    private void LoadState()
    {
        if (!File.Exists(StatePath)) return;
        try
        {
            var data = JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(StatePath));
            if (data == null) return;
            foreach (var pair in data)
            {
                var ip = NormalizeIp(pair.Key);
                if (ip.Length > 0 && pair.Value > DateTimeOffset.UtcNow) _blockedIps[ip] = pair.Value;
            }
        }
        catch (Exception ex) { Logger.LogError(ex, "Failed to load temporary IP blocks."); }
    }

    private void SaveState()
    {
        try { File.WriteAllText(StatePath, JsonSerializer.Serialize(_blockedIps, _jsonOptions)); }
        catch (Exception ex) { Logger.LogError(ex, "Failed to save temporary IP blocks."); }
    }

    private sealed class Config
    {
        public int MaxPlayersPerIp { get; set; } = 2;
        public int BlockMinutes { get; set; } = 30;
        public bool EnableIpAllowlist { get; set; } = false;
        public List<string> AllowedIps { get; set; } = new();
    }
}
