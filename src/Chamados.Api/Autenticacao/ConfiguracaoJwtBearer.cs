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
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            // Um JWT só é aceito se tiver sido emitido por esta API (issuer) e para ela (audience), se a
            // assinatura estiver correta e se ainda estiver no prazo.
            ValidIssuer = jwt.Emissor,
            ValidAudience = jwt.Audiencia,
            IssuerSigningKey = TokenServico.CriarChave(jwt),
            ValidateIssuerSigningKey = true,
            // Aceita só o algoritmo que a API usa para assinar. Isso evita que alguém escolha outro, em um tipo de
            // ataque conhecido como "confusão de algoritmos".
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            RequireExpirationTime = true,
            ValidateLifetime = true,
            // O padrão é 5 minutos de tolerância. Com ele, o token de 15 minutos valeria 20.
            ClockSkew = TimeSpan.Zero,
            // Indica quais claims preenchem User.Identity.Name e o perfil usado em [Authorize(Roles = "...")].
            NameClaimType = ClaimsJwt.Nome,
            RoleClaimType = ClaimsJwt.Perfil,
        };
        // EVENTOS permitem executar código em certos momentos da autenticação:
        //   OnTokenValidated:       o JWT passou nas validações acima, e agora conferimos a sessão.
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
    /// Roda depois que a assinatura e a validade do JWT foram aceitas. Confere a sessão no banco, para que
    /// logout, desativação e troca de perfil valham já na próxima requisição, sem esperar o JWT expirar.
    /// </summary>
    private static async Task ConferirSessaoAsync(TokenValidatedContext contexto)
    {
        // Um JWT costuma ser STATELESS: a API consegue validá-lo sem consultar o banco. É rápido, mas não
        // permite cancelar um token antes do prazo. Aqui, aceitamos fazer uma consulta por requisição para
        // poder cancelar o acesso na hora.
        //
        // "(ClaimsIdentity)" é uma conversão de tipo (cast). Ela lança uma exceção se o objeto não for desse
        // tipo.
        var http = contexto.HttpContext;
        var identidade = (ClaimsIdentity)contexto.Principal!.Identity!;

        // TryParse tenta converter o texto e retorna true ou false, sem lançar uma exceção se não conseguir.
        // Já "out var sessaoId" cria a variável que recebe o valor convertido.
        if (!Guid.TryParse(identidade.FindFirst(ClaimsJwt.SessaoId)?.Value, out var sessaoId) ||
            !int.TryParse(identidade.FindFirst(ClaimsJwt.UsuarioId)?.Value, out var usuarioId))
        {
            contexto.Fail("O JWT não identifica o usuário e a sessão.");
            return;
        }

        // A opção mais comum é receber as dependências pelo construtor, mas aqui isso não funcionaria. As
        // opções do JWT são criadas uma vez e reutilizadas, enquanto AutenticacaoServico é Scoped (um por
        // requisição). Por isso, pedimos o serviço da requisição atual.
        var autenticacao = http.RequestServices.GetRequiredService<AutenticacaoServico>();
        var perfil = await autenticacao.BuscarPerfilAtualAsync(sessaoId, usuarioId, http.RequestAborted);
        if (perfil is null)
        {
            // HttpContext.Items guarda dados só durante esta requisição. O TratadorDeErros lê este valor para
            // montar a mensagem. Em seguida, Fail recusa a autenticação. Se a rota exigir login, a API responde 401.
            http.Items[ItemSessaoEncerrada] = true;
            contexto.Fail("Sessão encerrada.");
            return;
        }

        // Vale o perfil do banco, e não o que estava no JWT quando ele foi emitido.
        identidade.TryRemoveClaim(identidade.FindFirst(ClaimsJwt.Perfil));
        identidade.AddClaim(new Claim(ClaimsJwt.Perfil, perfil.Value.ToString()));
    }

    public void Configure(JwtBearerOptions bearer) => Configure(Options.DefaultName, bearer);
}
