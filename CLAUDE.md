# Dota Manager

Jogo de navegador de gestão de equipe de Dota 2. Especificação completa em docs/DESIGN.md: leia a seção relevante antes de implementar qualquer coisa.

## Regras
- .NET 10, C#, nullable habilitado, warnings como erro (Directory.Build.props).
- DotaManager.Simulation não faz I/O: nada de HttpClient, DbContext, DateTime.Now ou Random sem seed.
- Toda aleatoriedade passa por IRandomSource com seed explícito.
- Constantes de balanceamento ficam em arquivos JSON em /data (position-weights.json, draft-order.json, balance.json), nunca hard-coded.
- Nenhum nome real de jogador profissional ou time real. Heróis reais via MetaSnapshot.
- Mudou o motor: rode o SimRunner e confira as metas da seção 7.8 antes de dar a tarefa por concluída.
- Testes xUnit para toda regra nova. Nomes de testes em português são aceitos.
- OpenDota: o plano gratuito limita ~60 chamadas/minuto. O OpenDotaClient respeita X-Rate-Limit-Remaining-Minute; não faça chamadas à API em testes (use tests/DotaManager.Tests/Fixtures).

## Comandos
- dotnet build
- dotnet test
- dotnet run --project src/DotaManager.SimRunner -- --matches 10000
- dotnet run --project src/DotaManager.DataLab -- sync-meta   (regera data/seed-meta.json a partir do OpenDota, ~3 min)
- dotnet run --project src/DotaManager.DataLab -- tier-list
- dotnet run --project src/DotaManager.Api   (GET /api/meta/heroes)

## Estado
- Fase 0 (fundação) e Fase 1 (meta) implementadas. Próxima: Fase 1.5 (DataLab com partidas reais) ou Fase 2 (motor).
