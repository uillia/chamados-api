using System.Net;
using System.Net.Http.Json;
using Chamados.Api.Contratos;
using Chamados.Api.Dados;
using Chamados.Api.Dominio;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

// FIXTURE é um objeto compartilhado entre testes. Com AssemblyFixture, a API e o banco são criados uma
// só vez para todo o projeto. As classes de teste recebem a ApiFabrica pelo construtor.
[assembly: AssemblyFixture(typeof(Chamados.Testes.Integracao.ApiFabrica))]

namespace Chamados.Testes.Integracao;

// TESTES DE INTEGRAÇÃO: verificam se as partes funcionam juntas (rotas, JWT, regras e banco).
// WebApplicationFactory<Program> executa a API na memória, e CreateClient() cria um HttpClient que
// envia requisições a ela sem usar a rede. O banco é um PostgreSQL de verdade, para que consultas,
// índices e transações funcionem como em produção.
// IAsyncLifetime permite preparar (InitializeAsync) e limpar (DisposeAsync) de forma assíncrona.
/// <summary>
/// Sobe a API inteira sobre um PostgreSQL real, com as tabelas criadas pelas migrations.
/// Cada execução cria um banco com nome único e o apaga no final.
/// </summary>
public class ApiFabrica : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Senha = "senha-de-teste";
    private const string EmailGestor = "gestor.inicial@example.com";

    private readonly string _conexao = CriarConexao();

    // Define as configurações usadas nos testes, como o banco, a chave do JWT e o primeiro gestor.
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Padrao", _conexao);
        builder.UseSetting("Banco:AplicarMigrations", "true");
        builder.UseSetting("Jwt:Chave", "chave-usada-somente-nos-testes-automatizados");
        builder.UseSetting("Gestor:Nome", "Gestor");
        builder.UseSetting("Gestor:Email", EmailGestor);
        builder.UseSetting("Gestor:Senha", Senha);
    }

    public ValueTask InitializeAsync()
    {
        // Sobe a API antes dos testes. Como eles rodam em paralelo, deixar para o primeiro uso a iniciaria duas vezes.
        _ = Services;
        return ValueTask.CompletedTask;
    }

    public override async ValueTask DisposeAsync()
    {
        // Com chaves, o escopo é descartado no fim deste bloco, e não só no fim do método.
        await using (var escopo = Services.CreateAsyncScope())
            await escopo.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();

        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>Entra com o gestor criado na inicialização da API.</summary>
    public Task<ClienteApi> EntrarComoGestorAsync() => EntrarAsync(EmailGestor);

    /// <summary>Cadastra um usuário pela API, ajusta o perfil como gestor e faz login.</summary>
    public async Task<ClienteApi> CriarUsuarioAsync(Perfil perfil)
    {
        var email = NovoEmail();
        var resposta = await CreateClient().PostAsJsonAsync(
            "/auth/register", new { nome = $"Usuário {perfil}", email, senha = Senha });
        var usuario = await resposta.LerAsync<UsuarioResposta>(HttpStatusCode.Created);

        if (perfil != Perfil.Solicitante)
        {
            var gestor = await EntrarComoGestorAsync();
            var alteracao = await gestor.PatchAsync($"/usuarios/{usuario.Id}", new { perfil = perfil.ToString() });
            await alteracao.LerAsync<UsuarioResposta>();
        }

        return await EntrarAsync(email);
    }

    public Task<ClienteApi> EntrarAsync(string email) => ClienteApi.EntrarAsync(CreateClient(), email, Senha);

    public static string NovoEmail() => $"{Guid.NewGuid():N}@example.com";

    private static string CriarConexao()
    {
        var servidor = Environment.GetEnvironmentVariable("TESTES_CONEXAO");
        if (string.IsNullOrWhiteSpace(servidor))
            throw new InvalidOperationException(
                "Defina TESTES_CONEXAO ou rode: docker compose -f docker-compose.testes.yml run --rm testes");

        // O nome do banco é sempre trocado, então o banco informado na variável nunca é apagado.
        return new NpgsqlConnectionStringBuilder(servidor)
        {
            Database = $"chamados_testes_{Guid.NewGuid():N}",
        }.ConnectionString;
    }
}
