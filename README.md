# DIVINE REALM

An idle god-sim with asynchronous multiplayer, for PC (mobile later).

You are a god who owns a private pocket world: a **realm**. Believers settle it, grow from barbarian tribes toward advanced civilizations, and pray. Their faith generates coins. You spend those coins on cards (buildings, creatures, plants, training methods, weapons) and place them into your realm. You can also give divine commands. The realm keeps living while you're offline. Later, gods will trade with each other, form pacts, and raid each other's realms.

> **Status:** early development. Phase 0 (toolchain) is done, and Phase 1 (headless simulation) is in progress. Nothing is playable yet.

---

## How the game works

| System | Summary |
|---|---|
| **Realm** | 100k–1M km², split into a graph of regions. Each region has a biome and climate with seasons. Each realm has a talent graded F–S and possibly a rare hidden talent. |
| **Believers** | Tracked as settlement populations, not individuals. Settlements advance through civilization stages: Barbarian → Ancient → Mortal → Tier 1–5 → a Growth Road (Cultivation / Martial / Machine). |
| **Faith economy** | Coins per day = Σ (population × faith per person at that stage). Each stage brings a big jump in faith. Demigod status unlocks at 1,000 coins/day. |
| **Ecosystem** | Species populations with predator/prey/grazing dynamics, carrying capacity, overgrazing and extinction. |
| **Buildings & cards** | A catalog of items with prices and effects, defined in JSON. Buildings produce resources on realm-year timers or give buffs in a radius. |
| **Divine commands** | Paid orders that believers follow ("focus on training", "don't hunt in X", "found a new city"). |
| **Time** | At x1 speed a realm lives **6 years per real day**: 1 season = 1 real hour. You can pay for faster speeds. Offline time is caught up when the realm loads. |
| **Military & multiplayer** | Armies, raids against snapshots of other realms, battle reports, a marketplace, and pacts. These come in later phases. |

---

## Tech stack

- **C# / .NET 10 (LTS)** everywhere
- **Simulation:** a pure class library with no engine, UI or network code, shared by every other part of the project
- **Client:** Godot 4.8 (.NET edition)
- **Server (planned):** ASP.NET Core + Entity Framework Core + PostgreSQL. The server is authoritative for all shared state.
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
tests/
  DivineRealm.Sim.Tests/    xUnit tests
tools/
  BalanceRunner/            Runs long simulations and exports CSV for balancing
```

Planned additions: `src/DivineRealm.Server/` (Phase 3) and `client/DivineRealmGodot/` (Phase 2).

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
dotnet run --project src/DivineRealm.Cli      # run the CLI (placeholder for now)
```

---

## Roadmap

- [x] **Phase 0: Toolchain.** .NET 10, Godot 4.8 .NET, solution scaffold
- [ ] **Phase 1: Headless simulation core** (terminal only)
  - [x] Deterministic PCG32 random number generator
  - [ ] Models: Realm, Region, Settlement, Species, Building, Inventory, Card, ArmyUnit, plus save/load to JSON
  - [ ] Game data loading from JSON
  - [ ] Season tick engine: ecosystem, food, population, faith, buildings, events
  - [ ] Shop, card placement, divine commands, time speed
  - [ ] CLI: `status`, `advance`, `shop`, `buy`, `place`, `command`, `sell`
  - [ ] Economy and ecosystem stability tests
  - [ ] BalanceRunner: a 1,000-year simulation with CSV export
- [ ] **Phase 2: Godot single-player client.** Map view, status panels, shop, time controls.
- [ ] **Phase 3: Server.** Accounts, persistent realms, offline catch-up.
- [ ] **Phase 4: Marketplace and direct trading**
- [ ] **Phase 5: Async raids and defense** with battle reports
- [ ] **Phase 6: Pacts, alliances, vassals, declared wars**
