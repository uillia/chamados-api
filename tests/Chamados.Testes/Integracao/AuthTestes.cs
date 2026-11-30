using System.Net;
using System.Net.Http.Json;
using Chamados.Api.Autenticacao;
using Chamados.Api.Contratos;
using Chamados.Api.Dominio;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Chamados.Testes.Integracao;

// O xUnit entrega a ApiFabrica compartilhada pelo construtor primário. Como os testes usam o mesmo
// banco, e classes diferentes podem rodar em paralelo, cada teste cria os usuários que vai alterar, com
// e-mails únicos. O gestor inicial é compartilhado, mas seus dados não mudam.
public class AuthTestes(ApiFabrica api)
{
    // Cancela as operações em andamento se a execução dos testes for interrompida.
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // [Fact] marca um teste sem parâmetros. Muitos testes seguem três passos, conhecidos como AAA:
    //   Arrange (preparar), Act (agir) e Assert (conferir o resultado).
    [Fact]
    public async Task Cadastro_cria_sempre_um_solicitante_e_nao_devolve_a_senha()
    {
        // O campo "perfil" é enviado de propósito: o cadastro público não pode criar gestores.
        var resposta = await api.CreateClient().PostAsJsonAsync(
            "/auth/register",
            new { nome = "Ana", email = ApiFabrica.NovoEmail(), senha = ApiFabrica.Senha, perfil = "Gestor" }, Ct);

        var usuario = await resposta.LerAsync<UsuarioResposta>(HttpStatusCode.Created);
        Assert.Equal(Perfil.Solicitante, usuario.Perfil);
        Assert.DoesNotContain("senha", await resposta.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Email_repetido_retorna_409_mesmo_com_maiusculas()
    {
        var http = api.CreateClient();
        var email = ApiFabrica.NovoEmail();
        var primeira = await http.PostAsJsonAsync(
            "/auth/register", new { nome = "Ana", email, senha = ApiFabrica.Senha }, Ct);
        await primeira.LerAsync<UsuarioResposta>(HttpStatusCode.Created);

        var segunda = await http.PostAsJsonAsync(
            "/auth/register", new { nome = "Ana", email = email.ToUpperInvariant(), senha = ApiFabrica.Senha }, Ct);

        await segunda.LerProblemaAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Cadastro_invalido_retorna_400_com_os_campos()
    {
        var resposta = await api.CreateClient().PostAsJsonAsync(
            "/auth/register", new { nome = "", email = "invalido", senha = "123" }, Ct);

        var problema = await resposta.LerProblemaAsync(HttpStatusCode.BadRequest);
        Assert.Equal(3, problema.GetProperty("errors").EnumerateObject().Count());
    }

    [Fact]
    public async Task Login_com_senha_errada_ou_email_inexistente_retorna_o_mesmo_401()
    {
        var http = api.CreateClient();
        var email = ApiFabrica.NovoEmail();
        await http.PostAsJsonAsync("/auth/register", new { nome = "Ana", email, senha = ApiFabrica.Senha }, Ct);

        var senhaErrada = await http.PostAsJsonAsync("/auth/login", new { email, senha = "outra-senha" }, Ct);
        var inexistente = await http.PostAsJsonAsync(
            "/auth/login", new { email = ApiFabrica.NovoEmail(), senha = ApiFabrica.Senha }, Ct);

        var problema1 = await senhaErrada.LerProblemaAsync(HttpStatusCode.Unauthorized);
        var problema2 = await inexistente.LerProblemaAsync(HttpStatusCode.Unauthorized);
        Assert.Equal(problema1.GetProperty("detail").GetString(), problema2.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Jwt_identifica_o_usuario_logado_e_vale_exatamente_15_minutos()
    {
        var cliente = await api.CriarUsuarioAsync(Perfil.Tecnico);

        var jwt = new JsonWebToken(cliente.Tokens.Token);
        Assert.Equal(cliente.UsuarioId.ToString(), jwt.Subject);
        Assert.Equal("Tecnico", jwt.GetClaim(ClaimsJwt.Perfil).Value);
        Assert.Equal(TimeSpan.FromMinutes(15), jwt.ValidTo - jwt.IssuedAt);
        Assert.Equal(900, cliente.Tokens.ExpiraEmSegundos);
    }

    [Fact]
    public async Task Jwt_e_recusado_depois_de_15_minutos_e_o_refresh_devolve_o_acesso()
    {
        var http = api.CreateClient();
        var cliente = await api.CriarUsuarioAsync(Perfil.Gestor);
        var tokens = cliente.Tokens;

        // Tokens emitidos no passado pelo serviço real. Os limites ficam perto dos 15 minutos
        // para provar que não existe tolerância.
        var quaseExpirado = EmitirNoPassado(cliente, TimeSpan.FromMinutes(14.5));
        var antes = await http.EnviarComTokenAsync(HttpMethod.Get, "/usuarios", quaseExpirado);
        Assert.Equal(HttpStatusCode.OK, antes.StatusCode);

        var recemExpirado = EmitirNoPassado(cliente, TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(2));
        var expirado = await http.EnviarComTokenAsync(HttpMethod.Get, "/usuarios", recemExpirado);
        var problema = await expirado.LerProblemaAsync(HttpStatusCode.Unauthorized);
        Assert.Equal("token_expirado", problema.GetProperty("codigo").GetString());

        var renovacao = await http.PostAsJsonAsync(
            "/auth/refresh", new { refreshToken = tokens.RefreshToken }, Ct);
        var novos = await renovacao.LerAsync<TokenResposta>();
        Assert.NotEqual(tokens.Token, novos.Token);

        var depois = await http.EnviarComTokenAsync(HttpMethod.Get, "/usuarios", novos.Token);
        Assert.Equal(HttpStatusCode.OK, depois.StatusCode);
    }

    [Fact]
    public async Task Rota_protegida_exige_jwt_valido()
    {
        const string rota = "/usuarios";
        var http = api.CreateClient();

        var semToken = await http.GetAsync(rota, Ct);
        var problema = await semToken.LerProblemaAsync(HttpStatusCode.Unauthorized);
        Assert.Equal("token_invalido", problema.GetProperty("codigo").GetString());

        var tokens = (await api.EntrarComoGestorAsync()).Tokens;
        var partes = tokens.Token.Split('.');
        var assinaturaFalsa = new string('A', partes[2].Length);
        var adulterado = await http.EnviarComTokenAsync(
            HttpMethod.Get, rota, $"{partes[0]}.{partes[1]}.{assinaturaFalsa}");
        await adulterado.LerProblemaAsync(HttpStatusCode.Unauthorized);

        // O refresh token não serve para acessar a API.
        var comRefresh = await http.EnviarComTokenAsync(HttpMethod.Get, rota, tokens.RefreshToken);
        await comRefresh.LerProblemaAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_bloqueia_o_jwt_na_hora_sem_afetar_outra_sessao()
    {
        var http = api.CreateClient();
        var cliente = await api.EntrarComoGestorAsync();
        var outroDispositivo = await api.EntrarComoGestorAsync();
        var tokens = cliente.Tokens;

        var saida = await http.PostAsJsonAsync("/auth/logout", new { refreshToken = tokens.RefreshToken }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, saida.StatusCode);

        // O JWT ainda está no prazo, mas a sessão dele não existe mais.
        var problema = await (await cliente.GetAsync("/usuarios")).LerProblemaAsync(HttpStatusCode.Unauthorized);
        Assert.Equal("sessao_encerrada", problema.GetProperty("codigo").GetString());
        Assert.Equal(HttpStatusCode.OK, (await outroDispositivo.GetAsync("/usuarios")).StatusCode);

        var renovacao = await http.PostAsJsonAsync(
            "/auth/refresh", new { refreshToken = tokens.RefreshToken }, Ct);
        await renovacao.LerProblemaAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Usuario_desativado_perde_o_acesso_na_hora()
    {
        var http = api.CreateClient();
        var email = ApiFabrica.NovoEmail();
        await http.PostAsJsonAsync("/auth/register", new { nome = "Ana", email, senha = ApiFabrica.Senha }, Ct);
        var usuario = await api.EntrarAsync(email);
        var gestor = await api.EntrarComoGestorAsync();

        var alteracao = await gestor.PatchAsync($"/usuarios/{usuario.UsuarioId}", new { ativo = false });
        Assert.False((await alteracao.LerAsync<UsuarioResposta>()).Ativo);

        var problema = await (await usuario.GetAsync("/usuarios")).LerProblemaAsync(HttpStatusCode.Unauthorized);
        Assert.Equal("sessao_encerrada", problema.GetProperty("codigo").GetString());

        var renovacao = await http.PostAsJsonAsync(
            "/auth/refresh", new { refreshToken = usuario.Tokens.RefreshToken }, Ct);
        await renovacao.LerProblemaAsync(HttpStatusCode.Unauthorized);

        var login = await http.PostAsJsonAsync("/auth/login", new { email, senha = ApiFabrica.Senha }, Ct);
        await login.LerProblemaAsync(HttpStatusCode.Unauthorized);

        // Reativar o usuário não devolve o acesso aos tokens antigos.
        await (await gestor.PatchAsync($"/usuarios/{usuario.UsuarioId}", new { ativo = true }))
            .LerAsync<UsuarioResposta>();
        await (await usuario.GetAsync("/usuarios")).LerProblemaAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Troca_de_perfil_vale_na_hora_com_o_mesmo_jwt()
    {
        var usuario = await api.CriarUsuarioAsync(Perfil.Gestor);
        var gestor = await api.EntrarComoGestorAsync();
        Assert.Equal(HttpStatusCode.OK, (await usuario.GetAsync("/usuarios")).StatusCode);

        await (await gestor.PatchAsync($"/usuarios/{usuario.UsuarioId}", new { perfil = "Solicitante" }))
            .LerAsync<UsuarioResposta>();
        await (await usuario.GetAsync("/usuarios")).LerProblemaAsync(HttpStatusCode.Forbidden);

        await (await gestor.PatchAsync($"/usuarios/{usuario.UsuarioId}", new { perfil = "Gestor" }))
            .LerAsync<UsuarioResposta>();
        Assert.Equal(HttpStatusCode.OK, (await usuario.GetAsync("/usuarios")).StatusCode);
    }

    [Fact]
    public async Task Jwt_renovado_traz_o_perfil_atual()
    {
        var usuario = await api.CriarUsuarioAsync(Perfil.Solicitante);
        var gestor = await api.EntrarComoGestorAsync();
        await (await gestor.PatchAsync($"/usuarios/{usuario.UsuarioId}", new { perfil = "Tecnico" }))
            .LerAsync<UsuarioResposta>();

        var renovacao = await api.CreateClient().PostAsJsonAsync(
            "/auth/refresh", new { refreshToken = usuario.Tokens.RefreshToken }, Ct);

        var jwt = new JsonWebToken((await renovacao.LerAsync<TokenResposta>()).Token);
        Assert.Equal("Tecnico", jwt.GetClaim(ClaimsJwt.Perfil).Value);
    }

    /// <summary>Usa a sessão real do cliente, porque a API a confere no banco.</summary>
    private string EmitirNoPassado(ClienteApi cliente, TimeSpan idade)
    {
        var sessaoId = Guid.Parse(new JsonWebToken(cliente.Tokens.Token).GetClaim(ClaimsJwt.SessaoId).Value);
        var opcoes = api.Services.GetRequiredService<IOptions<JwtOpcoes>>();
        var usuario = new Usuario { Id = cliente.UsuarioId, Nome = "Teste", Email = "teste@example.com" };
        return new TokenServico(opcoes, new RelogioAtrasado(idade)).EmitirJwt(usuario, sessaoId);
    }

    // Objeto usado no lugar do real durante um teste (test double). Ele faz o TokenServico "voltar no
    // tempo" e gerar um JWT antigo, sem esperar 15 minutos. Isso é possível porque TokenServico recebe o
    // relógio pelo construtor.
    private sealed class RelogioAtrasado(TimeSpan atraso) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow - atraso;
    }

    // [Theory] roda o mesmo teste várias vezes, uma para cada [InlineData].
    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/swagger/index.html")]
    public async Task Rotas_publicas_respondem_sem_login(string rota)
    {
        var resposta = await api.CreateClient().GetAsync(rota, Ct);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
    }
}
