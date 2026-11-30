using System.Security.Claims;
using System.Security.Cryptography;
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
    public const string SessaoId = JwtRegisteredClaimNames.Sid;
    public const string Perfil = "perfil";
}

// CONSTRUTOR PRIMÁRIO: "opcoes" e "relogio" chegam por injeção de dependência e podem ser usados na
// classe toda. Este serviço é Singleton, o que é seguro porque não guarda dados de cada usuário.
public class TokenServico(IOptions<JwtOpcoes> opcoes, TimeProvider relogio)
{
    private readonly JsonWebTokenHandler _handler = new();

    /// <summary>Emite o JWT com os dados do usuário dono da sessão.</summary>
    public string EmitirJwt(Usuario usuario, Guid sessaoId)
    {
        var jwt = opcoes.Value;
        var agora = relogio.GetUtcNow().UtcDateTime;

        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Emissor,
            Audience = jwt.Audiencia,
            IssuedAt = agora,
            NotBefore = agora,
            Expires = agora + JwtOpcoes.Validade,
            Subject = new ClaimsIdentity(
            [
                new Claim(ClaimsJwt.UsuarioId, usuario.Id.ToString()),
                new Claim(ClaimsJwt.Nome, usuario.Nome),
                new Claim(ClaimsJwt.Email, usuario.Email),
                new Claim(ClaimsJwt.Perfil, usuario.Perfil.ToString()),
                new Claim(ClaimsJwt.SessaoId, sessaoId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            ]),
            // HMAC-SHA256 é um algoritmo simétrico: usa a MESMA chave para assinar e conferir. Quem tiver essa
            // chave pode criar tokens que passam na verificação da assinatura. Por isso, ela fica em uma variável
            // de ambiente, e não no código.
            SigningCredentials = new SigningCredentials(CriarChave(jwt), SecurityAlgorithms.HmacSha256),
        });
    }

    public static SymmetricSecurityKey CriarChave(JwtOpcoes jwt) => new(Encoding.UTF8.GetBytes(jwt.Chave));

    // RandomNumberGenerator gera valores seguros para criptografia. Não use a classe Random em tokens e
    // senhas, porque os valores dela podem ser previstos. Base64Url converte os bytes em texto que pode
    // ser usado em URLs.
    public static string GerarRefreshToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    /// <summary>SHA-256 basta aqui: o token tem 256 bits aleatórios, ao contrário de uma senha.</summary>
    public static string CalcularHash(string refreshToken) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
}
