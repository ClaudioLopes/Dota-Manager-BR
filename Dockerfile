# Dota Manager: Api + front Blazor WebAssembly numa imagem só (DESIGN.md 9.4).
# Build:   docker build -t dota-manager .
# Rodar:   docker run -p 8080:8080 -v dm-data:/data dota-manager

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# global.json fica de fora: ele fixa a versão do SDK da máquina de desenvolvimento.
COPY Directory.Build.props DotaManager.slnx ./
COPY src/ src/
COPY data/ data/
RUN dotnet publish src/DotaManager.Api -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# Banco e backups no volume persistente montado em /data.
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    ConnectionStrings__Default="Data Source=/data/dotamanager.db" \
    Backup__Path=/data/backups \
    Backup__Keep=7 \
    Data__Path=/app/data
EXPOSE 8080
ENTRYPOINT ["dotnet", "DotaManager.Api.dll"]
