using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Chamados.Api.Autenticacao;

// Define como a API valida os JWTs. Esta configuração fica em uma classe, e não em uma lambda de
// Program.cs, para receber JwtOpcoes por injeção de dependência.
// Implementar uma INTERFACE (IConfigureNamedOptions) obriga a classe a ter os métodos que ela define.
// O ASP.NET os chama quando precisa destas opções.
public class ConfiguracaoJwtBearer(IOptions<JwtOpcoes> opcoes) : IConfigureNamedOptions<JwtBearerOptions>
{
    /// <summary>Marca a requisição para que o 401 informe ao cliente que basta renovar o token.</summary>
    public const string ItemTokenExpirado = "token_expirado";

    /// <summary>Marca a requisição para que o 401 informe que é preciso fazer login de novo.</summary>
    public const string ItemSessaoEncerrada = "sessao_encerrada";

    public void Configure(string? nome, JwtBearerOptions bearer)
    {
        // Uma API pode ter várias formas de autenticação, cada uma com um nome. Esta classe só configura a
        // que usa JWT.
        if (nome != JwtBearerDefaults.AuthenticationScheme)
            return;

        var jwt = opcoes.Value;
        // Mantém os nomes originais das claims, como "sub". Por padrão, o .NET troca alguns deles por nomes
        // longos, em formato de URL.
        bearer.MapInboundClaims = false;
        // As regras de validação ficam em TokenServico, porque o refresh token também as usa.
        bearer.TokenValidationParameters = TokenServico.CriarValidacao(jwt, jwt.Audiencia);
        // Indica quais claims preenchem User.Identity.Name e o perfil usado em [Authorize(Roles = "...")].
        bearer.TokenValidationParameters.NameClaimType = ClaimsJwt.Nome;
        bearer.TokenValidationParameters.RoleClaimType = ClaimsJwt.Perfil;
        // EVENTOS permitem executar código em certos momentos da autenticação:
        //   OnTokenValidated:       o JWT passou nas validações acima, e agora conferimos a sessão e o usuário.
        //   OnAuthenticationFailed: a validação do JWT falhou, por exemplo, porque ele expirou.
        bearer.Events = new JwtBearerEvents
        {
            OnTokenValidated = ConferirSessaoAsync,
            OnAuthenticationFailed = contexto =>
            {
                if (contexto.Exception is SecurityTokenExpiredException)
                    contexto.HttpContext.Items[ItemTokenExpirado] = true;
                return Task.CompletedTask;
            },
        };
    }

    /// <summary>
    /// Roda depois que a assinatura e a validade do JWT foram aceitas. Confere se a sessão está no prazo
    /// e consulta o usuário no banco, para que desativação e troca de perfil valham já na próxima requisição.
    /// </summary>
    private static async Task ConferirSessaoAsync(TokenValidatedContext contexto)
    {
        // Um JWT costuma ser STATELESS: a API consegue validá-lo sem consultar o banco. É rápido, mas não
        // permite cancelar um token antes do prazo. Aqui, fazemos uma consulta por requisição para barrar na
        // hora quem foi desativado. Já o logout não é registrado no banco, então não cancela os tokens.
        //
        // "(ClaimsIdentity)" é uma conversão de tipo (cast). Ela lança uma exceção se o objeto não for desse
        // tipo.
        var http = contexto.HttpContext;
        var identidade = (ClaimsIdentity)contexto.Principal!.Identity!;

        // TryParse tenta converter o texto e retorna true ou false, sem lançar uma exceção se não conseguir.
        // Já "out var usuarioId" cria a variável que recebe o valor convertido.
        if (!long.TryParse(identidade.FindFirst(ClaimsJwt.UsuarioId)?.Value, out var usuarioId) ||
            !long.TryParse(identidade.FindFirst(ClaimsJwt.SessaoExpiraEm)?.Value, out var fimDaSessao))
        {
            contexto.Fail("O JWT não identifica o usuário e a sessão.");
            return;
        }

        // A opção mais comum é receber as dependências pelo construtor, mas aqui isso não funcionaria. As
        // opções do JWT são criadas uma vez e reutilizadas, enquanto AutenticacaoServico é Scoped (um por
        // requisição). Por isso, pedimos o serviço da requisição atual.
        var autenticacao = http.RequestServices.GetRequiredService<AutenticacaoServico>();
        var perfil = await autenticacao.BuscarPerfilAtualAsync(
            usuarioId, EpochTime.DateTime(fimDaSessao), http.RequestAborted);
        if (perfil is null)
        {
            // HttpContext.Items guarda dados só durante esta requisição. O TratadorDeErros lê este valor para
            // montar a mensagem. Em seguida, Fail recusa a autenticação. Se a rota exigir login, a API responde 401.
            http.Items[ItemSessaoEncerrada] = true;
            contexto.Fail("Sessão expirada ou usuário desativado.");
            return;
        }

        // Vale o perfil do banco, e não o que estava no JWT quando ele foi emitido.
        identidade.TryRemoveClaim(identidade.FindFirst(ClaimsJwt.Perfil));
        identidade.AddClaim(new Claim(ClaimsJwt.Perfil, perfil.Value.ToString()));
    }

    public void Configure(JwtBearerOptions bearer) => Configure(Options.DefaultName, bearer);
}
