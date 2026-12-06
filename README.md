# RezBot — AntiBot for CS2

CounterStrikeSharp plugin for connection-flood mitigation.

## Target
- CounterStrikeSharp 1.0.381
- .NET 10
- Linux CS2 dedicated server

## Initial policy
- Exact IP matching only (no subnet matching).
- Maximum 2 simultaneously connected human players per exact IP.
- When a third connection from the same IP is observed, reject that connection and temporarily block that IP for 30 minutes.
- Existing two players are not kicked.
- Bots are ignored by the per-IP player limit.
- Admin/IP allowlist is optional and disabled by default.

## Important limitation
CounterStrikeSharp's public client-connect listener is observational; it does not provide a reliable pre-network admission gate for packets that never become a game client. The plugin can detect and kick a connection once the engine exposes it, but it cannot stop volumetric UDP floods or protect slots before the callback. Use host-level DDoS filtering/firewall for that layer.

The first implementation is a conservative plugin-side layer. Do not treat it as a substitute for provider mitigation.

## Build
Open `src/RezBot/RezBot.csproj` with .NET 10 SDK and build:
```bash
dotnet build src/RezBot/RezBot.csproj -c Release
```

Copy the resulting `RezBot.dll` and `RezBot.deps.json` into:
`addons/counterstrikesharp/plugins/RezBot/`

The plugin writes its config and state under its CounterStrikeSharp module directory.
