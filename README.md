# Empire

Online multiplayer version of the party name-guessing game. A .NET 10 MAUI iOS app talks to an ASP.NET Core SignalR server, and the server is authoritative for every rule.

```
src/Empire.Core     Rules engine (pure, deterministic) + DTOs shared by server and client
src/Empire.Server   SignalR hub, in-memory rooms, server-side timers
src/Empire.App      .NET MAUI app (iOS target; Android-ready structure)
tests/Empire.Tests  Engine tests, hub integration tests, secrecy tests (xUnit)
```

## Rule decisions

These resolve ambiguities in the original spec:

1. A disconnected player keeps their seat for 60 s. Mid-round the seat is never removed: an expired player stays as an emperor who is skipped but can still be guessed and absorbed. In the lobby, expired seats are removed. At round over they're kept for the results and pruned when the next round starts.
2. For "fewer than 2 connected emperors ends the round", a player counts as connected until their 60 s grace runs out, so brief network blips don't end games.
3. If that rule ends the round and several emperors tie for the largest empire, every tied emperor scores a point.
4. A wrong guess against a disconnected target passes the turn to the next connected emperor in seat order after the target.
5. With the submission timer off, the host gets a **Start now** button. Anyone who hasn't submitted gets a name from the decoy list.
6. Guesses are free text only. You "pick" the target player, not the name.
7. In **Always visible** (easy) mode the reveal window covers the whole guessing phase. The server skips the timed reveal and keeps sending the list.
8. Reveal durations: short = 10 s + 2 s/name, normal = 20 s + 3 s/name, long = 30 s + 5 s/name.
9. Guessing a name that's already public (a subject's) counts as wrong, like any bluff.
10. Fewer than 4 players disables Start. A round already in progress continues.
11. New players can't join mid-round. They can join in the lobby or at round over.

Also: names match case-insensitively, ignoring whitespace, punctuation and accents ("Beyoncé" = "beyonce"). Display names must be unique within a room. A player who leaves mid-round keeps their seat until the round ends. With the guess log off (memory mode), each guess is still announced as a toast but isn't kept in a log until round over.

**Secrecy.** The server never broadcasts game state. `Projection.For(state, playerId)` builds each player's own view, and that is the only data sent. The tests serialize what each client actually receives over the wire and assert that no unrevealed names, decoy markers, out-of-window name lists or device IDs appear.

## Prerequisites

- .NET SDK 10.0.4xx with the MAUI workload: `dotnet workload install maui`
- Xcode (for iOS). The project sets `ValidateXcodeVersion=false` because the installed iOS workload pins Xcode 27.0 and this Mac has 27.1. Remove it once the workload catches up.

## Run the server locally

```bash
cd src/Empire.Server
dotnet run              # listens on http://0.0.0.0:5080
curl http://localhost:5080/health
```

Settings live in `appsettings.json` under `Empire`: `RoomIdleMinutes` (30), `TickMilliseconds` (250), `MaxRooms` (1000).

## Run the app in the simulator

```bash
# terminal 1
dotnet run --project src/Empire.Server

# terminal 2
dotnet build src/Empire.App -t:Run -f net10.0-ios -p:RuntimeIdentifier=iossimulator-arm64
```

Debug builds default to `http://localhost:5080`, and the simulator shares the Mac's localhost. To point the app somewhere else, open **Settings** on the Home screen, enter the URL, then tap **Test** and **Save**. Release builds default to whatever you pass as `-p:EmpireServerUrl=...` (see TestFlight below).

To use a physical phone against your Mac during development, enter `http://<your-mac>.local:5080` in Settings. `NSAllowsLocalNetworking` permits plain http to `.local` hosts.

## Test with several simulators

A game needs 4 players. Each simulator has its own device ID, so each one is a separate player.

```bash
APP=src/Empire.App/bin/Debug/net10.0-ios/iossimulator-arm64/Empire.App.app
xcrun simctl list devices available | grep iPhone      # pick 4 device ids
for SIM in <id1> <id2> <id3> <id4>; do
  xcrun simctl boot $SIM; xcrun simctl install $SIM "$APP"
done
open -a Simulator
```

Create a room on the first simulator. Then, instead of typing the code on the other three, launch them straight into the room (a Debug-only hook):

```bash
SIMCTL_CHILD_EMPIRE_AUTOJOIN=ABCDE SIMCTL_CHILD_EMPIRE_NAME=Bob xcrun simctl launch <id2> com.teniotech.empire
```

## Tests

```bash
dotnet test tests/Empire.Tests
```

- `Core/*`: every rule, including duplicate submissions, guessing a decoy, guessing your own name, absorbing an emperor who has subjects, timeouts, disconnects and grace periods, the final two emperors, ties, and host succession.
- `Server/HubTests`: real Kestrel on a loopback port with a fake clock and manual ticks. Covers the full round over the wire, reconnect/rejoin, idle expiry and room closing.
- `Server/WireSecrecyTests`: asserts on the raw JSON each client receives.

## Deploy the server to IIS

1. On the server, install the **ASP.NET Core 10 Hosting Bundle** and enable the IIS feature **WebSocket Protocol** (Server Manager → Web Server → Application Development).
2. Publish:
   ```bash
   dotnet publish src/Empire.Server -c Release -o ./publish
   ```
   `web.config` is included and sets in-process hosting with WebSockets enabled.
3. Create a site or app pointing at the publish folder. App pool settings:
   - .NET CLR version: **No Managed Code**
   - **Maximum Worker Processes = 1**. Rooms live in memory, so a web garden would split them.
   - Idle Time-out = **0**, Start Mode = **AlwaysRunning**, and the site's Preload Enabled = **True**. Recycling or idling the pool drops every live game.
   - Disable the periodic recycle (Regular Time Interval = 0), or schedule it for the middle of the night.
4. Bind **HTTPS** with a real certificate (e.g. win-acme / Let's Encrypt). iOS requires HTTPS for non-local hosts.
5. Check it: `https://your-host/health` should return `{"status":"ok",...}`.

If you have no IIS box exposed to the internet, the same publish output runs on Azure App Service (Windows or Linux). Turn on **Web sockets** and **Always On**, and keep it to a single instance.

## Distribute with TestFlight

You need a paid **Apple Developer Program** membership.

1. **Identifiers:** at developer.apple.com, create an App ID, e.g. `com.yourname.empire`.
2. **Certificate and profile:** create an *Apple Distribution* certificate (or let Xcode do it under Settings → Accounts). Then create an *App Store Connect* provisioning profile for that App ID and install it (double-click it).
3. **App Store Connect:** under My Apps → **+** → New App, choose iOS and pick the same bundle ID.
4. **Build the .ipa** (bump `ApplicationVersion` for every upload):
   ```bash
   dotnet publish src/Empire.App -f net10.0-ios -c Release \
     -p:RuntimeIdentifier=ios-arm64 -p:ArchiveOnBuild=true \
     -p:ApplicationId=com.yourname.empire \
     -p:ApplicationVersion=1 \
     -p:CodesignKey="Apple Distribution: Your Name (TEAMID)" \
     -p:CodesignProvision="Your App Store Profile Name" \
     -p:EmpireServerUrl=https://empire.yourdomain.com
   ```
   The .ipa lands in `src/Empire.App/bin/Release/net10.0-ios/ios-arm64/publish/`.
5. **Upload** with Apple's **Transporter** app (Mac App Store): drag in the .ipa and click Deliver. Processing takes about 10–30 minutes.
6. **Testers:** in App Store Connect → TestFlight:
   - *Internal testing* (up to 100 people who are members of your App Store Connect team): no review needed.
   - *External testing*: create a group and add emails or enable a **public link**. The first build of each version goes through a short Beta App Review.
   Family install the **TestFlight** app and accept the invite. TestFlight builds expire after 90 days, so upload a new one to keep playing.

`Info.plist` already sets `ITSAppUsesNonExemptEncryption = false`, so uploads skip the export-compliance question.
