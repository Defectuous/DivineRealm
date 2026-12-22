# REALMFORGE

A god game in the style of a colony sim. You are a young god who owns a pocket world. Races live there, and you guide their believers with divine gifts. Their faith makes you stronger: you rise through the ranks from G to SSS+, become a Demigod and then a God, and conquer NPC gods to take their cores.

- **Always online:** the server owns every realm and runs all of the simulation. The client only shows it and sends your choices.
- **Time:** by default 1 real day is 1 realm year. Ad boosts give up to 6 × 2 hours at 10× speed per day; there are no paid boosts at launch. Whenever players interact, time runs 1:1.
- **Two map levels:** a hex map of the whole realm, simulated in summary, and a detailed tile map of each zone, where pawns have needs and jobs.
- PC first, phone second.

> The previous game in this repository, DIVINE REALM, is archived under the git tag `divine-realm-final` (branch `archive/divine-realm`). The hosting setup and the sign-in were kept; everything else starts from scratch.

## Status

Steps 1 and 2 of the build order are done:

- **The colony** ([src/Realmforge.Sim/Zones](src/Realmforge.Sim/Zones)): each realm has a 48×48 home zone with 8 believers (pawns). They eat, sleep and pray at the shrine, and work by the priorities you set: they guard, build, farm, hunt, gather and haul. They sow and harvest the fields you mark, cut wood, and raise the walls and beds you plan. Winter stops the crops. Wolves raid every few weeks, and believers can be wounded and killed, even while you're offline. Wanderers sometimes join. All of it runs on the server, round the clock.
- **Realms** ([src/Realmforge.Sim](src/Realmforge.Sim)): one realm per account, stored in PostgreSQL. Its clock runs on the server whether or not you're online, at 1 real day = 1 realm year (360 days, 4 seasons; a realm day lasts 4 real minutes). Ad boosts run it at 10× for 2 hours, 6 times a day; the ads themselves come later. A new realm starts at rank G with 8 believers, each giving 1 faith a day.
- **Game server** ([src/Realmforge.Server](src/Realmforge.Server)): ASP.NET Core on .NET 10, with accounts and sign-in (Discord, Google, plus a name-only dev sign-in for testing) and a PostgreSQL database.
- **Hosting:** Docker Compose on the Ubuntu home server, reachable on the home network, over Tailscale, and publicly via Tailscale Funnel.
- **Godot client** ([client/RealmforgeGodot](client/RealmforgeGodot)): sign in, create your realm, and watch the colony live, RimWorld-style. The map fills the window, with resources and the date across the top and the believers' portraits below them. The bottom bar has Zones (growing zones), Build (walls, beds), Orders (cancel/deconstruct), the Work table for everyone's priorities, and the Chronicle. Click a believer or a tile to inspect it. Controls: WASD or the arrow keys pan, the wheel zooms, middle-drag pans, right-click cancels, F fits the map. It also has the boost button; there are no real ads yet, so it grants the boost straight away. Art: Kenney's [Roguelike/RPG pack](https://opengameart.org/content/roguelikerpg-pack-1700-tiles) and [Roguelike Characters](https://opengameart.org/content/roguelike-character-pack) (CC0); the deer and wolf are drawn in code.
- **Tests** ([tests](tests)): xUnit tests of the simulation (including a full unattended year) and of the server, which runs in memory.

## Build order

From the design document:

1. **Server skeleton and accounts:** login, one realm per account stored in PostgreSQL, and the realm tick running on the server. *(done)*
2. **Zone map prototype on that server:** one hex, 8 pawns, needs, jobs, a farm, a wall, a wild-animal raid. *(done)*
3. **Realm hex map** with the summary simulation.
4. … and so on through the rest of the design document's steps.

## Getting started

Prerequisites: the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for PostgreSQL on your PC, Docker Desktop.

```bash
dotnet build              # build everything (Realmforge.sln)
dotnet test               # run the tests
dotnet run --project src/Realmforge.Server      # http://localhost:5248
```

In development the server keeps its data in a SQLite file (`src/Realmforge.Server/realmforge-dev.db`, not committed) and allows the dev sign-in. Try it:

```bash
curl -X POST http://localhost:5248/auth/dev -H "Content-Type: application/json" -d '{"name":"Zeus"}'
curl http://localhost:5248/api/me -H "Authorization: Bearer TOKEN_FROM_ABOVE"
curl -X POST http://localhost:5248/api/realm -H "Authorization: Bearer TOKEN" -H "Content-Type: application/json" -d '{"name":"Olympus"}'
curl http://localhost:5248/api/realm -H "Authorization: Bearer TOKEN"            # the realm, up to now
curl -X POST http://localhost:5248/api/realm/boost -H "Authorization: Bearer TOKEN"   # 10x for 2 hours
```

### Play with the Godot client

Open `client/RealmforgeGodot/project.godot` in Godot 4.8 (.NET edition) and press Play, or run it directly:

```bash
C:/Tools/GoDot/Godot_v4.8-stable_mono_win64.exe --path client/RealmforgeGodot
```

It connects to the home server (`http://192.168.1.151:5248`) by default; type another address on the sign-in screen to change it. The sign-in is remembered in `%APPDATA%\Realmforge\account.json`. Test flags go after `--`, for example `-- --server http://localhost:5248 --dev-login Zeus --new Olympus --zoom 3` (see [Main.cs](client/RealmforgeGodot/scripts/Main.cs)).

### Discord and Google sign-in

To enable **Discord**, create an application at <https://discord.com/developers/applications>, add the redirect `http://localhost:5248/auth/callback/discord` under OAuth2, then store its keys outside the repo:

```bash
dotnet user-secrets --project src/Realmforge.Server set "Auth:Discord:ClientId" "YOUR_ID"
dotnet user-secrets --project src/Realmforge.Server set "Auth:Discord:ClientSecret" "YOUR_SECRET"
```

**Google** works the same way. In the Google Cloud console, create an OAuth client ID of type *Web application* with the redirect `http://localhost:5248/auth/callback/google`, then set `Auth:Google:ClientId` and `Auth:Google:ClientSecret`.

### PostgreSQL on your PC

The real database is PostgreSQL 18, run with Docker using [docker-compose.yml](docker-compose.yml). On startup the server creates and upgrades its own tables, using the EF Core migrations in `src/Realmforge.Server/Storage/Migrations`.

```bash
docker compose up -d db                                                    # start PostgreSQL
dotnet run --project src/Realmforge.Server --launch-profile postgres       # server uses it
```

If you change the database model (the classes in `Storage/GameDb.cs`), you need a new migration. A test fails until you add one:

```bash
dotnet tool restore                                   # once: installs dotnet-ef for this repo
dotnet ef migrations add SomeName --project src/Realmforge.Server --output-dir Storage/Migrations
```

## Hosting on the Linux server

The game server and PostgreSQL run in Docker on any Linux machine. The only thing to install there is Docker: run `sudo apt-get install docker.io docker-compose-v2`, then `sudo usermod -aG docker $USER`, then log in again.

```bash
git clone https://github.com/Defectuous/DivineRealm.git ~/divinerealm
cd ~/divinerealm
cat > .env <<EOF
POSTGRES_PASSWORD=$(openssl rand -base64 32 | tr -d '/+=')
JWT_KEY=$(openssl rand -base64 48 | tr -d '/+=')
COMPOSE_PROFILES=server
SERVER_BIND=0.0.0.0
DEV_LOGIN=true
EOF
chmod 600 .env
docker compose up -d --build
```

To update the server to the latest code on GitHub, run `~/divinerealm/deploy/update.sh`.

- The database listens only on the server itself. The game server reaches it over Docker's private network.
- **Port 5248** is for your home network and Tailscale. The dev sign-in works there if `DEV_LOGIN=true`.
- **Port 5249** is the public port. Only the server itself can reach it, so an HTTPS proxy such as Tailscale Funnel can publish it. The dev sign-in is never allowed on this port, because with it anyone could sign in as anyone.
- All `.env` settings are listed at the top of [docker-compose.yml](docker-compose.yml), including the Discord and Google keys.

**Play from anywhere with Tailscale.** Install [Tailscale](https://tailscale.com/download) on the server and on each player's computer, all signed in to the same tailnet. Players then connect to `http://defectserver:5248`. Nothing is opened to the internet.

**Public HTTPS with Tailscale Funnel.** `tailscale funnel --bg 5249` publishes the public port at `https://SERVER_NAME.YOUR-TAILNET.ts.net` with a certificate, with no domain or router changes needed. Outside players need Discord or Google sign-in.

## Repository layout

```text
Realmforge.sln
src/Realmforge.Sim/             the simulation: realm state, calendar, clock, boosts (no server code)
  Zones/                        the colony: map, pawns and their jobs, animals, raids, player orders
src/Realmforge.Server/          game server: sign-in, accounts, realms, database (EF Core)
  Auth/                         Discord/Google/dev sign-in, JWT tokens
  Realms/                       realm API, the background tick worker
  Storage/                      database model and migrations
  Dockerfile
client/RealmforgeGodot/         Godot 4 game client: sign-in, realm screen, colony map
  assets/kenney-roguelike/      tile and character art (CC0, see License.txt)
tests/Realmforge.Sim.Tests/     xUnit tests of the simulation
tests/Realmforge.Server.Tests/  xUnit tests (in-memory server, SQLite)
docker-compose.yml              PostgreSQL + game server
deploy/update.sh                update a hosted server
```
