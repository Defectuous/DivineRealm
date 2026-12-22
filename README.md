# DIVINE REALM

An idle god-sim with asynchronous multiplayer, for PC (mobile later).

You are a god who owns a private pocket world: a **realm**. Believers settle it, grow from barbarian tribes toward advanced civilizations, and pray. Their faith generates coins. You spend those coins on cards (buildings, creatures, plants, training methods, weapons) and place them into your realm. You can also give divine commands. The realm keeps living while you're offline. Later, gods will trade with each other, form pacts, and raid each other's realms.

> **Status:** Phases 1 and 2 are complete and Phase 3 (the server) is under way. The game is playable in the terminal or the Godot client, offline or online against a local server. Balance numbers are first-pass placeholders.

---

## Play it now

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
git clone https://github.com/Defectuous/DivineRealm.git
cd DivineRealm
dotnet run --project src/DivineRealm.Cli
```

Name your realm and you're its god. The realm is saved to `saves/realm.json` after every command. **Time runs in real time:** one season per 15 real minutes at x1, so 24 realm years pass per real day, even while the game is closed (up to 90 days or 50,000 seasons of absence are caught up). New realms start at a free x10 until their first blessing; faster speeds unlock as your believers advance. Use `--save other.json` to keep a second realm.

### Or play in the Godot client

Open `client/DivineRealmGodot/project.godot` in the [Godot 4.8 .NET edition](https://godotengine.org/download/) and press **F5**, or run it directly:

```bash
Godot_v4.8-stable_mono_win64.exe --path client/DivineRealmGodot
```

It plays the same simulation as the CLI, on a hex map of the realm (scroll to zoom, drag to move, **Fit** or F to see it all): click regions and settlements for details, buy and place cards from the Shop and Cards tabs, issue divine commands, bless settlements, and pick the time speed in the top bar.

The start screen offers two ways to play:

- **Play offline:** the realm is saved in `%APPDATA%\DivineRealm\realm.json` (separate from the CLI's) and simulated on your computer. The Realm tab has a sandbox to skip years.
- **Play online:** the realm lives on a game server, which runs all the simulation; the client only shows it and sends your actions. Sign in with Discord or Google (opens your browser), or with any name on a development server. The sign-in is remembered in `%APPDATA%\DivineRealm\account.json`; **Sign out** forgets it.

For testing, arguments after `--` are accepted, for example `--save PATH`, `--new NAME`, `--online URL --dev-login NAME`, `--buy ITEM`, `--advance YEARS`, `--screenshot PATH`. The full list is at the top of [Main.cs](client/DivineRealmGodot/scripts/Main.cs).

### Run the game server

```bash
dotnet run --project src/DivineRealm.Server      # http://localhost:5248
```

In development the server keeps its data in a SQLite file (`src/DivineRealm.Server/divinerealm-dev.db`, not committed) and allows the name-only dev sign-in. Each account has one realm; it's caught up to the present whenever it's loaded, so idle realms cost nothing.

To enable **Discord** sign-in, create an application at <https://discord.com/developers/applications>, add the redirect `http://localhost:5248/auth/callback/discord` under OAuth2, then store its keys outside the repo:

```bash
dotnet user-secrets --project src/DivineRealm.Server set "Auth:Discord:ClientId" "YOUR_ID"
dotnet user-secrets --project src/DivineRealm.Server set "Auth:Discord:ClientSecret" "YOUR_SECRET"
```

**Google** works the same way: in the Google Cloud console create an OAuth client ID of type *Web application* with the redirect `http://localhost:5248/auth/callback/google`, and set `Auth:Google:ClientId` / `Auth:Google:ClientSecret`.

### Use PostgreSQL instead of SQLite

The real database is PostgreSQL 18, run with Docker using [docker-compose.yml](docker-compose.yml). The server creates and upgrades its tables itself on startup (EF Core migrations in `src/DivineRealm.Server/Storage/Migrations`).

**On this computer** (needs Docker Desktop running):

```bash
docker compose up -d db                                                    # start PostgreSQL
dotnet run --project src/DivineRealm.Server --launch-profile postgres      # server uses it
```

**Changing the database model** (the classes in `Storage/GameDb.cs`) needs a new migration; a test fails until you add one:

```bash
dotnet tool restore                                   # once: installs dotnet-ef for this repo
dotnet ef migrations add SomeName --project src/DivineRealm.Server --output-dir Storage/Migrations
```

### Host the game server on a Linux machine

The whole server (game server + PostgreSQL) runs in Docker on any Linux box; the only thing to install there is Docker (`sudo apt-get install docker.io docker-compose-v2`, then `sudo usermod -aG docker $USER` and log in again).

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

Players on your home network then use `http://SERVER_IP:5248` in the client's start screen. To update the server to the latest code: `~/divinerealm/deploy/update.sh`.

- The database listens only on the server itself; the game server reaches it over Docker's private network.
- **Port 5248** is for your home network (and Tailscale). The name-only dev sign-in works there if `DEV_LOGIN=true`.
- **Port 5249** is the public port, open only to the server itself, for an HTTPS proxy such as Tailscale Funnel. Dev sign-in is never allowed on it, because anyone could sign in as anyone.
- `.env` settings are listed at the top of [docker-compose.yml](docker-compose.yml), including the Discord/Google keys.

**Play from anywhere with Tailscale.** Install [Tailscale](https://tailscale.com/download) on the server (`curl -fsSL https://tailscale.com/install.sh | sh`, then `sudo tailscale up`) and on each player's computer, signed in to the same tailnet (or invite friends to it). Players then use `http://SERVER_NAME:5248`, e.g. `http://defectserver:5248`. Nothing is opened to the internet.

**Public HTTPS with Tailscale Funnel.** `tailscale funnel --bg 5249` publishes the public port at `https://SERVER_NAME.YOUR-TAILNET.ts.net`, with a certificate, without a domain or router changes (approve Funnel once in the Tailscale admin page when asked). Only port 5249 is published, so dev sign-in is not available there; outside players need Discord or Google sign-in.
### A first session

```
status                      overview: coins, faith, believers, what the next stage needs
regions                     the map: biomes, vegetation, who lives where
shop                        browse cards
buy berry_thicket           buy a card (+8% food)
place berry_thicket r1      place it in region r1
buy goat_herd               20 goats: meat without hunting
place goat_herd s1          give them to settlement s1
command focus_learning s1   divine command on settlement s1
advance 20                  SANDBOX: skip 20 years instantly, for testing
ascend s1                   bless a ready settlement into its next age
log                         what happened
```

### All commands

| Command | What it does |
|---|---|
| `status` (`s`) | Realm overview and the next goal |
| `regions` (`r`), `region <id>` | Map; wildlife, buildings and active effects in one region |
| `settlements` (`t`), `settlement <id>` | Settlements; one settlement's detail, livestock and next-stage requirements |
| `ascend <settlement>` | Bless a ready settlement into its next stage (costs coins from Mortal on) |
| `army` | Army units, gear, formation and power |
| `shop [category]` | Cards: plant, creature, livestock, building, training, weapon |
| `buy <item> [qty]` | Buy cards into your inventory |
| `inventory` (`i`) | Your cards and resources |
| `place <item> <target>` | Region (`r1`) for buildings, plants and creatures; settlement (`s1`) for livestock and training; unit (`u1`) for weapons |
| `sell <id> [qty\|all]` | Sell resources (e.g. Moon Dew), or unused cards for half price |
| `commands`, `command <id> [target]` | List / issue divine commands |
| `formation <unit> <id>` | Change a unit's formation |
| `speed [x]` | Show or set time speed (paid with a share of each season's faith; faster speeds unlock with the ages; free up to x10 until the first blessing) |
| `advance <years>` (`a`) | Sandbox: run years instantly |
| `log [n]` | Recent history |
| `save`, `quit` | Save; save and exit |

### Tips

- Faith depends on population, stage **and stability**: unhappy believers pray half-heartedly.
- **Believers never advance on their own.** When a settlement meets a stage's requirements the chronicle says it `awaits your blessing`; then `ascend` it. The first blessing (Ancient) is free. After that a blessing costs **a number of days of that settlement's own faith** (3.6 days for Mortal, rising to 90 for Tier 7, then 60–70 for Tiers 8–10), so each age takes longer in real time however big the realm grows. Each stage also has a minimum price that doubles every tier (Mortal 1,500, Tier 1 15,000 … Tier 10 7.68M).
- Reaching **Ancient** multiplies faith per believer by 100. Check `settlement s1` to see what's missing.
- **Mortal** needs two settlements. `command found_city <region>` sends settlers to a neighbouring region.
- Believers hunt for meat. A huge civilization can hunt species to extinction; `command ban_hunting <region>` protects them.
- **Livestock** (goats, sheep, chickens, pigs, cattle) feed their settlement before anyone hunts, so wildlife is spared. Herds grow up to what the village can tend, graze the region's plants, and sheep and chickens also give wool and eggs to sell.
- Releasing wolves keeps grazers in check, but wolves also kill believers.

---

## How the game works

| System | Summary |
|---|---|
| **Realm** | 100k–1M km²: a generated island of hexes with hills, mountains, lakes and rivers, and a climate (cold north, wet coasts). The land is split into regions; each takes its biome from its climate. Terrain gives bonuses: rivers, lakes and coast add food, hills and mountains add defence (tunable in `balance.json`). Each realm has a talent graded F–S and possibly a rare hidden talent. |
| **Believers** | Tracked as settlement populations, not individuals. Settlements advance through civilization stages: Barbarian → Ancient → Mortal → Tier 1–10 → a Growth Road (Cultivation / Martial / Machine). |
| **Faith economy** | Coins per day = Σ (population × faith per person at that stage). Each stage brings a big jump in faith. Demigod status unlocks at 300 million coins/day of faith (around Tier 7). |
| **Ecosystem** | Wild species (deer, bison, elk, boar, goats, fish, wolves, bears, lynx, crocodiles, ...) with predator/prey/grazing dynamics, carrying capacity, overgrazing and extinction. |
| **Livestock** | Cultivated herds owned by settlements. They supply meat (less hunting needed) and products, and compete with wild grazers for plants. |
| **Buildings & cards** | A catalog of items with prices and effects, defined in JSON. Buildings produce resources on realm-year timers or give buffs in a radius. |
| **Divine commands** | Paid orders that believers follow ("focus on training", "don't hunt in X", "found a new city"). |
| **Time** | At x1 a realm lives **24 years per real day**: 1 season = 15 real minutes (`seasonRealMinutes` in balance.json). Speeds up to x500, unlocked by age (x2 Ancient, x5 Mortal, x10 Tier 2, x50 Tier 4, x100 Tier 6, x500 Tier 8). Faster time is paid with a share of faith (x2 40% … x500 99%), so it never runs you dry: speed mostly grows the realm faster, while coins per real day rise only gently (x10 ≈ 1.8×, x500 ≈ 4.7×). New realms get a free x10 until their first blessing. Offline time is caught up when the realm loads (capped at 90 days or 50,000 seasons). A dedicated player reaches Tier 10 in about two months. |
| **Military** | Training cards turn believers into soldiers (at most 10% of a town); gear and formations multiply their power. A region's defence = its soldiers + half of those elsewhere + a militia of its believers, times walls and terrain. |
| **NPC gods** | Online, a public pool of 12 computer gods plays its own realms with the same actions as players (blessing, building, training, arming). Once your realm reaches Mortal they start raiding you, with forces sized to 60–120% of your defence (about one raid every few realm decades, at most one per 3 real hours). Raid them back from the **Rivals** tab: win to loot coins and resources; break a world (too few soldiers left) and it falls, giving you half its coins plus every resource and card it stored, while a newborn god takes its place. Battles roll seeded dice on the power ratio; both sides get a battle report. Losing costs soldiers, coins, believers and buildings in the raided region, but a player's realm never falls. |
| **Multiplayer** | Raids between players, a marketplace, and pacts come in later phases. |

---

## Tech stack

- **C# / .NET 10 (LTS)** everywhere
- **Simulation:** a pure class library with no engine, UI or network code, shared by every other part of the project
- **Client:** Godot 4.8 (.NET edition)
- **Server:** ASP.NET Core minimal APIs + Entity Framework Core (PostgreSQL 18 in Docker; SQLite for quick development and tests), sign-in with Discord/Google and JWT tokens. The server is authoritative for all shared state.
- **Tests:** xUnit
- **Game data:** JSON files loaded with `System.Text.Json`, so balance can be tuned without recompiling
- **Determinism:** randomness comes from our own seeded [PCG32](src/DivineRealm.Sim/Core/Pcg32.cs) generator, never `System.Random`, so the same seed gives the same realm on every platform. Coins and resources are integers (`long`).

---

## Repository layout

```
DivineRealm.sln
src/
  DivineRealm.Sim/          Simulation core: models, tick engine, economy, ecosystem, combat
  DivineRealm.Data/         JSON game data and loaders (references Sim)
  DivineRealm.Cli/          Console app to play and test the simulation
  DivineRealm.Server/       ASP.NET Core game server: accounts, sign-in, realms
tests/
  DivineRealm.Sim.Tests/    xUnit tests for the simulation
  DivineRealm.Server.Tests/ xUnit tests for the server API
tools/
  BalanceRunner/            Runs long simulations and exports CSV for balancing
client/
  DivineRealmGodot/         Godot 4.8 .NET client (offline or online)
```

**Dependency rule:** `Sim` depends on nothing. Everything else may reference `Sim` and `Data`. `Sim` must never reference `Data`.

---

## Getting started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- *Optional:* VS Code with the **C# Dev Kit** extension
- *Optional, for the client from Phase 2:* [Godot 4.8 .NET edition](https://godotengine.org/download/). Get the **.NET** build: its file names contain `mono`.

### Build, test, run

```bash
git clone https://github.com/Defectuous/DivineRealm.git
cd DivineRealm

dotnet build                                  # build everything
dotnet test                                   # run all tests
dotnet run --project src/DivineRealm.Cli      # play
```

### Tuning balance

All game numbers live in [src/DivineRealm.Data/GameData/](src/DivineRealm.Data/GameData/), with comments:

| File | Contents |
|---|---|
| `balance.json` | Global constants: starting coins, ecosystem rates, famine, disease, season length, speeds and their faith share, ... |
| `stages.json` | Each civilization stage's faith, growth, housing, requirements and blessing price (minimum and faith-days) |
| `biomes.json`, `species.json`, `livestock.json` | Terrain, wildlife and cultivated animals |
| `buildings.json`, `shop.json` | What can be built and what it costs |
| `military.json`, `talents.json`, `commands.json`, `events.json`, `resources.json` | The rest |

Edit a file and run again; the build copies it over and the loader reports any mistake by file and field. Then check the effect with the BalanceRunner:

```bash
# 1,000 realm years, one CSV row per year (coins, faith, population, stage, every species, ...)
dotnet run --project tools/BalanceRunner -- --years 1000 --seed 1 --strategy scripted --out balance.csv
```

To see how long the game takes in **real time**, run the pacing report. It plays the scripted god on several seeds and prints, for each age, the realm year, the real time and the coins per real day. `max` means a dedicated player who always uses the fastest unlocked speed:

```bash
dotnet run --project tools/BalanceRunner -c Release -- --pacing 1 --seeds 5 --years 250000 --speeds max,10
```

`--strategy idle` lets the realm run with no god; `scripted` blesses ready settlements, keeps livestock, buys a standard set of buildings and founds cities. (An idle realm now stays Barbarian, since every stage needs the god.) `--dump 1` prints every region and the chronicle at the end. Open the CSV in a spreadsheet to chart it.

---

## How the simulation works

One **tick** is one season. Each tick runs, in order:

1. **Ecosystem**: vegetation regrows logistically (none in winter). Each grazer species eats its share of the reachable plants. Predators eat meat from a capped share of their prey. Hungry animals breed less and starve.
2. **Settlements**: crops, herds and hunting produce food (herd meat first, so less is hunted). Food is eaten or rots; shortfalls cause famine. Then births (more with plenty of food and stability), deaths, disease from overcrowding, predator attacks, knowledge, stability and soldier training.
3. **Expansion**: settlements that meet a stage's requirements announce they're ready; the god advances them with `ascend`. Crowded settlements found new towns, and unstable ones may fall into civil war.
4. **Buildings** produce resources on their timers.
5. **Random events**: plague, harvest, drought, beasts, omens, fire.
6. **Faith**: each season pays 1/24 of the stages' daily faith (minus the speed's share, if any).

Effects from talents, buildings in range and divine commands are added up per region each tick. The code lives in [src/DivineRealm.Sim/Engine/](src/DivineRealm.Sim/Engine/).

---

## Roadmap

- [x] **Phase 0: Toolchain.** .NET 10, Godot 4.8 .NET, solution scaffold
- [x] **Phase 1: Headless simulation core** (terminal only)
  - [x] Deterministic PCG32 random number generator
  - [x] Models: Realm, Region, Settlement, Species, Building, Inventory, Card, ArmyUnit, plus save/load to JSON
  - [x] Game data loading from JSON, with validation
  - [x] Season tick engine: ecosystem, food, population, faith, buildings, events
  - [x] Shop, card placement, divine commands, time speed, offline catch-up
  - [x] Playable CLI
  - [x] Economy and ecosystem stability tests
  - [x] BalanceRunner: a 1,000-year simulation with CSV export
  - [x] Balance pass: blessings required for every stage, livestock, more wildlife, Tier 1+ buildings, gear and training, 90-day offline cap
  - [x] Tiers 6–10, blessing costs doubling per tier, a wonder for each new tier
  - [x] Pacing pass: speeds unlock by age, blessings priced in days of faith, Demigod around Tier 7 (`BalanceRunner --pacing 1`)
- [x] **Phase 2: Godot single-player client**
  - [x] Project, real-time game loop, autosave, top bar, chronicle, new-realm screen
  - [x] Map view of regions and settlements, details panel, blessing (ascend) button
- [x] Hex world map: generated terrain, rivers, climate-based biomes, terrain bonuses, zoom and pan (older saves get a map built around their regions)
  - [x] Shop, inventory (cards and resources) and card placement on the map
  - [x] Divine commands (with map targeting), speed picker, realm tab (talents, army and formations, sandbox skip)
- [ ] **Phase 3: Server.** Accounts, persistent realms, offline catch-up.
  - [x] Game server: Discord/Google/dev sign-in, one realm per account, catch-up on access, all actions on the server
  - [x] Client online mode: start screen, sign-in through the browser, realm played through the server
  - [x] PostgreSQL 18 in Docker, EF Core migrations, database on the Ubuntu home server
  - [x] Game server hosted on the Ubuntu server (Docker), home-network access, public port without dev sign-in
  - [x] Tailscale access from anywhere
  - [x] Public HTTPS address (Tailscale Funnel), dev sign-in refused there
  - [ ] Discord/Google sign-in on the hosted server
- [ ] **Phase 4: Marketplace and direct trading**
- [ ] **Phase 5: Async raids and defense** with battle reports
  - [x] Battle system (seeded dice, outcome table, losses, loot, ruins, fallen worlds) and battle reports
  - [x] NPC gods: shared pool on the server, GodAi players, raids on players after Mortal, player raids, conquest and spoils (`BalanceRunner --npc 1` shows how they grow)
  - [x] Client Rivals tab: scouting, choosing units, raiding, battle reports
  - [ ] Raids between players
- [ ] **Phase 6: Pacts, alliances, vassals, declared wars**
