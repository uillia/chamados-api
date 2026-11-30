# Build em duas etapas (multi-stage). A primeira usa o SDK, que tem o compilador.
# A imagem final só tem o necessário para rodar a API, então é menor e mais segura.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /codigo

# Restaura antes de copiar o código para aproveitar o cache de camadas.
COPY Directory.Build.props ./
COPY src/Chamados.Api/Chamados.Api.csproj src/Chamados.Api/
RUN dotnet restore src/Chamados.Api

COPY src/ src/
# "publish" compila a API e reúne os arquivos para execução. "Release" ativa as otimizações.
RUN dotnet publish src/Chamados.Api -c Release -o /app --no-restore /p:UseAppHost=false

# Segunda etapa: copia da primeira só o resultado do publish. O código-fonte fica de fora.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app ./

# Usuário sem privilégios que já vem na imagem da Microsoft.
USER $APP_UID
# EXPOSE só documenta a porta. Quem a publica na máquina é "ports", no docker-compose.yml.
EXPOSE 8080
ENTRYPOINT ["dotnet", "Chamados.Api.dll"]
