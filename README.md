# Dota Manager

Jogo de navegador, gratuito e sem fins comerciais, em que você é o manager de uma organização de Dota 2. Heróis e meta reais (OpenDota); jogadores, times e torneios fictícios. Especificação: [docs/DESIGN.md](docs/DESIGN.md).

## Estrutura

| Projeto | Papel |
| --- | --- |
| `src/DotaManager.Domain` | Entidades e regras puras (MetaSnapshot, HeroMeta, HeroPair) |
| `src/DotaManager.Simulation` | Geração de jogadores, IA de draft, motor de partida com narração e fator decisivo, harness de calibração e backtest. Sem I/O; RNG com seed (`IRandomSource`) |
| `src/DotaManager.Meta` | Cliente OpenDota e cálculo do snapshot (HeroPower, tiers, counters, sinergia, posições, curvas) |
| `src/DotaManager.Application` | Casos de uso (`CareerService`: treino, escalação, draft, propostas) e portas (`IMetaSnapshotStore`) |
| `src/DotaManager.Infrastructure` | EF Core + SQLite, `MetaSyncJob` (diário 05:00 UTC), carga do seed |
| `src/DotaManager.Api` | REST da seção 9.3 e hospedagem do front; carreiras salvas no SQLite |
| `src/DotaManager.Web` | Blazor WebAssembly: painel, elenco, treino e draft, mercado, draft ao vivo, relatório da partida, tabela, TI, inbox |
| `src/DotaManager.Contracts` | DTOs compartilhados entre Api e Web |
| `src/DotaManager.SimRunner` | Calibração: cenários da seção 7.8, metas reais, backtest e partidas narradas |
| `src/DotaManager.DataLab` | Ferramenta offline: `sync-meta`, `tier-list`, `real-data`, `verify` |
| `tests/DotaManager.Tests` | xUnit com respostas gravadas da API |

## Rodando

```powershell
dotnet run --project src/DotaManager.Api --urls http://localhost:5199 --Meta:SyncEnabled=false
```

Depois abra http://localhost:5199 no navegador. Outros comandos:

```powershell
dotnet test
dotnet run --project src/DotaManager.SimRunner -c Release -- --matches 10000
dotnet run --project src/DotaManager.SimRunner -c Release -- --career 3
```

Deploy no Fly.io: veja [docs/DEPLOY.md](docs/DEPLOY.md) (Dockerfile e `fly.toml` na raiz).

`data/seed-meta.json` é o snapshot offline: o jogo e os testes rodam sem rede. Para regerar: `dotnet run --project src/DotaManager.DataLab -- sync-meta` (opcional: variável `OPENDOTA_API_KEY`).
