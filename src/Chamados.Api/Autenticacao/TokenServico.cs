using System.Security.Claims;
using System.Text;
using Chamados.Api.Dominio;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Chamados.Api.Autenticacao;

// Um JWT tem três partes separadas por pontos: cabeçalho.conteúdo.assinatura. As informações do
// conteúdo se chamam CLAIMS. Ele NÃO é criptografado, e qualquer pessoa com o token pode lê-lo. Por
// isso, nunca coloque senhas nele. A assinatura serve para descobrir se o conteúdo foi alterado.
public static class ClaimsJwt
{
    public const string UsuarioId = JwtRegisteredClaimNames.Sub;
    public const string Nome = JwtRegisteredClaimNames.Name;
    public const string Email = JwtRegisteredClaimNames.Email;
    public const string SessaoExpiraEm = "sessao_exp";
    public const string Perfil = "perfil";
}

/// <summary>Dados de um refresh token válido.</summary>
public record DadosRefresh(long UsuarioId, DateTime SessaoExpiraEm);

// CONSTRUTOR PRIMÁRIO: "opcoes" e "relogio" chegam por injeção de dependência e podem ser usados na
// classe toda. Este serviço é Singleton, o que é seguro porque não guarda dados de cada usuário.
public class TokenServico(IOptions<JwtOpcoes> opcoes, TimeProvider relogio)
{
    private readonly JsonWebTokenHandler _handler = new();

    /// <summary>Emite o JWT de 15 minutos, com os dados do usuário e a data em que a sessão termina.</summary>
    public string EmitirJwt(Usuario usuario, DateTime sessaoExpiraEm)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;

        return Emitir(opcoes.Value.Audiencia, agora, agora + JwtOpcoes.Validade,
        [
            new Claim(ClaimsJwt.UsuarioId, usuario.Id.ToString()),
            new Claim(ClaimsJwt.Nome, usuario.Nome),
            new Claim(ClaimsJwt.Email, usuario.Email),
            new Claim(ClaimsJwt.Perfil, usuario.Perfil.ToString()),
            // Impede que um JWT renovado perto do fim da sessão continue valendo depois dela.
            new Claim(
                ClaimsJwt.SessaoExpiraEm, EpochTime.GetIntDate(sessaoExpiraEm).ToString(), ClaimValueTypes.Integer64),
        ]);
    }

    /// <summary>
    /// Emite o refresh token, que também é um JWT e vale até o fim da sessão. Como ele não fica no banco,
    /// não dá para cancelá-lo antes do prazo.
    /// </summary>
    public string EmitirRefreshToken(Usuario usuario, DateTime sessaoExpiraEm) =>
        Emitir(AudienciaRefresh(opcoes.Value), relogio.GetUtcNow().UtcDateTime, sessaoExpiraEm,
            [new Claim(ClaimsJwt.UsuarioId, usuario.Id.ToString())]);

    /// <summary>Retorna os dados do refresh token, ou nulo se ele for inválido ou estiver vencido.</summary>
    public async Task<DadosRefresh?> LerRefreshTokenAsync(string refreshToken)
    {
        var resultado = await _handler.ValidateTokenAsync(
            refreshToken, CriarValidacao(opcoes.Value, AudienciaRefresh(opcoes.Value)));

        // "is JsonWebToken jwt" verifica o tipo e guarda o token na variável "jwt".
        return resultado.IsValid && resultado.SecurityToken is JsonWebToken jwt &&
               long.TryParse(jwt.Subject, out var usuarioId)
            ? new DadosRefresh(usuarioId, jwt.ValidTo)
            : null;
    }

    /// <summary>Regras para aceitar um token. São as mesmas para os dois tipos: só o público muda.</summary>
    public static TokenValidationParameters CriarValidacao(JwtOpcoes jwt, string audiencia) => new()
    {
        // Um token só é aceito se tiver sido emitido por esta API (issuer) e para este uso (audience), se a
        // assinatura estiver correta e se ainda estiver no prazo.
        ValidIssuer = jwt.Emissor,
        ValidAudience = audiencia,
        IssuerSigningKey = CriarChave(jwt),
        ValidateIssuerSigningKey = true,
        // Aceita só o algoritmo que a API usa para assinar. Isso evita que alguém escolha outro, em um tipo de
        // ataque conhecido como "confusão de algoritmos".
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        RequireExpirationTime = true,
        ValidateLifetime = true,
        // O padrão é 5 minutos de tolerância. Com ele, o token de 15 minutos valeria 20.
        ClockSkew = TimeSpan.Zero,
    };

    private string Emitir(string audiencia, DateTime agora, DateTime expiraEm, IEnumerable<Claim> claims) =>
        _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = opcoes.Value.Emissor,
            Audience = audiencia,
            IssuedAt = agora,
            NotBefore = agora,
            Expires = expiraEm,
            // "[.. claims, x]" cria uma lista com todas as claims recebidas e mais uma. Jti é o id único do token.
            Subject = new ClaimsIdentity(
                [.. claims, new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())]),
            // HMAC-SHA256 é um algoritmo simétrico: usa a MESMA chave para assinar e conferir. Quem tiver essa
            // chave pode criar tokens que passam na verificação da assinatura. Por isso, ela fica em uma variável
            // de ambiente, e não no código.
            SigningCredentials = new SigningCredentials(CriarChave(opcoes.Value), SecurityAlgorithms.HmacSha256),
        });

    // Os dois tokens usam a mesma chave. Com públicos (audiences) diferentes, o refresh token não é aceito
    // nas rotas protegidas, e o JWT de 15 minutos não serve para renovar.
    private static string AudienciaRefresh(JwtOpcoes jwt) => $"{jwt.Audiencia}:refresh";

    private static SymmetricSecurityKey CriarChave(JwtOpcoes jwt) => new(Encoding.UTF8.GetBytes(jwt.Chave));
}
