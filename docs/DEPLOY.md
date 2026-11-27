# Deploy no Fly.io

O jogo roda numa máquina só: a Api serve o front Blazor e guarda tudo num SQLite no volume `/data`, com backup diário em `/data/backups` (últimos 7).

## Antes do primeiro deploy

1. Instale o `flyctl` (já instalado nesta máquina em `~/.fly/bin`) e entre na sua conta:

   ```powershell
   flyctl auth login
   ```

2. Troque `app` no `fly.toml` por um nome único (ex.: `dota-manager-seunome`).

3. Crie o app e o volume na região de São Paulo (1 GB basta para anos de carreiras):

   ```powershell
   flyctl apps create dota-manager-seunome
   ```

   ```powershell
   flyctl volumes create dotamanager_data --region gru --size 1 --app dota-manager-seunome
   ```

## Deploy

```powershell
flyctl deploy
```

O Fly constrói a imagem pelo `Dockerfile`, sobe a máquina e espera o `/healthz` responder. Na primeira subida o banco é criado pelas migrations do EF e o meta vem do `data/seed-meta.json`; um minuto depois o job do meta checa se há patch novo no OpenDota.

Mantenha uma máquina só (SQLite não aceita duas escrevendo no mesmo arquivo):

```powershell
flyctl scale count 1
```

## Operação

- Logs: `flyctl logs`
- Saúde: `https://dota-manager-seunome.fly.dev/healthz`
- Listar backups: `flyctl ssh console -C "ls -la /data/backups"`
- Baixar um backup:

  ```powershell
  flyctl ssh sftp get /data/backups/dotamanager-AAAAMMDD-HHMMSS.db
  ```

- Restaurar: pare a máquina, copie o backup sobre `/data/dotamanager.db` (via `flyctl ssh sftp shell`) e suba de novo.

## Observações

- Sem login: cada navegador recebe uma chave guardada no `localStorage`, e só vê as carreiras dele. Limpar os dados do site perde o acesso às carreiras (elas continuam no banco).
- A máquina dorme sem acessos (`auto_stop_machines`). O backup e a checagem do meta rodam quando ela está acordada: na subida e nos horários agendados.
- Patch novo do OpenDota não muda carreiras no meio da temporada: cada carreira adota o meta mais recente só na virada (DESIGN.md 3.5).
- Uma `OPENDOTA_API_KEY` opcional pode ir como secret: `flyctl secrets set OpenDota__ApiKey=...`.

## Rodar a imagem localmente

```powershell
docker build -t dota-manager .
```

```powershell
docker run --rm -p 8080:8080 -v dm-data:/data -e Meta__SyncEnabled=false dota-manager
```

Depois abra http://localhost:8080.
