using Chamados.Api.Contratos;
using Chamados.Api.Dados;
using Chamados.Api.Dominio;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Chamados.Api.Autenticacao;

// SERVIÇO com a lógica de cadastro, login e sessões. Os parâmetros do construtor primário chegam por
// injeção de dependência. Ele é Scoped porque usa o AppDbContext, que também é Scoped.
//
// Ele usa dois tipos de token:
//   JWT:           vale 15 minutos e é enviado em todas as chamadas às rotas protegidas.
//   Refresh token: vale até o fim da sessão (8 horas, por padrão) e só é enviado para renovar o JWT ou sair.
// Nenhum dos dois fica no banco: a API confia na assinatura. Por isso, o logout não consegue cancelá-los.
public class AutenticacaoServico(
    AppDbContext db,
    IPasswordHasher<Usuario> hasher,
    TokenServico tokens,
    IOptions<JwtOpcoes> opcoes,
    TimeProvider relogio,
    ILogger<AutenticacaoServico> logger)
{
    private const string SessaoInvalida =
        "Sessão expirada ou inválida, ou usuário desativado. Faça login novamente.";

    // Usado quando o e-mail não existe, para que a resposta leve o mesmo tempo
    // e não revele quais e-mails estão cadastrados.
    private static readonly Usuario UsuarioFicticio = new() { Nome = "", Email = "" };
    private static readonly string HashFicticio =
        new PasswordHasher<Usuario>().HashPassword(UsuarioFicticio, Guid.NewGuid().ToString());

    public async Task<Usuario> RegistrarUsuarios(RegistrarRequisicao dados, CancellationToken ct)
    {
        var usuario = new Usuario
        {
            Nome = dados.Nome.Trim(),
            Email = Usuario.NormalizarEmail(dados.Email),
            Perfil = Perfil.Solicitante,
        };
        // HashPassword usa um SALT, um valor aleatório que faz senhas iguais gerarem hashes diferentes.
        // O cálculo é lento de propósito, para dificultar tentativas de descobrir a senha.
        usuario.SenhaHash = hasher.HashPassword(usuario, dados.Senha);
        db.Usuarios.Add(usuario);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        // O índice único decide, então dois cadastros simultâneos também são barrados.
        // O "when" é um FILTRO DE EXCEÇÃO: o catch só captura o erro se a condição for verdadeira. Aqui, ele
        // só trata a violação de índice único. Qualquer outro erro do banco segue adiante e vira 500.
        catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflitoException("Este e-mail já está cadastrado.");
        }

        logger.LogInformation("Usuário {UsuarioId} cadastrado", usuario.Id);
        return usuario;
    }

    public async Task<TokenResposta> EntrarAsync(LoginRequisicao dados, CancellationToken ct)
    {
        var email = Usuario.NormalizarEmail(dados.Email);
        // SingleOrDefaultAsync retorna o único resultado ou nulo, se não houver nenhum. Se houver mais de um,
        // lança uma exceção. Já FirstOrDefaultAsync retorna o primeiro, mesmo que existam outros.
        // ToLower vira lower(email) no SQL: usa o índice único do banco e também encontra e-mails que outro
        // sistema tenha gravado com maiúsculas.
        var usuario = await db.Usuarios.SingleOrDefaultAsync(u => u.Email.ToLower() == email, ct);

        var resultado = hasher.VerifyHashedPassword(
            // "usuario?.SenhaHash" resulta em nulo se o usuário for nulo, em vez de causar um erro. Nesse caso, o
            // "??" usa o hash fictício.
            usuario ?? UsuarioFicticio, usuario?.SenhaHash ?? HashFicticio, dados.Senha);

        // "is not { Ativo: true }" cobre dois casos: o usuário é nulo ou está inativo.
        if (usuario is not { Ativo: true } || resultado == PasswordVerificationResult.Failed)
        {
            logger.LogWarning("Login recusado para o usuário {UsuarioId}", usuario?.Id);
            throw new NaoAutenticadoException("E-mail ou senha inválidos.");
        }

        // A senha está certa, mas o hash foi gerado com uma configuração antiga. Como temos a senha neste
        // momento, aproveitamos para gerar um hash atualizado.
        if (resultado == PasswordVerificationResult.SuccessRehashNeeded)
        {
            usuario.SenhaHash = hasher.HashPassword(usuario, dados.Senha);
            await db.SaveChangesAsync(ct);
        }

        // O JWT guarda datas em segundos inteiros. Arredondar aqui faz o login e o refresh mostrarem a mesma data.
        var fim = relogio.GetUtcNow().AddHours(opcoes.Value.SessaoHoras).ToUnixTimeSeconds();
        var sessaoExpiraEm = DateTimeOffset.FromUnixTimeSeconds(fim).UtcDateTime;

        logger.LogInformation("Usuário {UsuarioId} entrou", usuario.Id);
        return CriarResposta(usuario, tokens.EmitirRefreshToken(usuario, sessaoExpiraEm), sessaoExpiraEm);
    }

    /// <summary>
    /// Emite outro JWT enquanto o refresh token valer, com os dados atuais do usuário.
    /// </summary>
    public async Task<TokenResposta> RenovarAsync(string refreshToken, CancellationToken ct)
    {
        var refresh = await tokens.LerRefreshTokenAsync(refreshToken)
            ?? throw new NaoAutenticadoException(SessaoInvalida);

        // A assinatura não diz se o usuário ainda está ativo. Por isso, consultamos o banco. AsNoTracking
        // desliga o acompanhamento de mudanças, porque aqui só lemos os dados.
        var usuario = await db.Usuarios.AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == refresh.UsuarioId && u.Ativo, ct)
            ?? throw new NaoAutenticadoException(SessaoInvalida);

        return CriarResposta(usuario, refreshToken, refresh.SessaoExpiraEm);
    }

    /// <summary>
    /// Retorna o perfil atual do usuário, ou nulo se a sessão terminou ou o usuário não está ativo.
    /// É chamado em toda requisição com JWT.
    /// </summary>
    public async Task<Perfil?> BuscarPerfilAtualAsync(long usuarioId, DateTime sessaoExpiraEm, CancellationToken ct)
    {
        if (sessaoExpiraEm <= relogio.GetUtcNow().UtcDateTime)
            return null;

        // Consulta rápida: busca o usuário pela chave primária e retorna só o perfil. Se ele não existir ou não
        // estiver ativo, o resultado é nulo. A conversão para "Perfil?" é essencial: sem ela, o resultado vazio
        // seria Solicitante, o valor 0 do enum, e o acesso seria liberado por engano.
        return await db.Usuarios
            .Where(u => u.Id == usuarioId && u.Ativo)
            .Select(u => (Perfil?)u.Perfil)
            .SingleOrDefaultAsync(ct);
    }

    private TokenResposta CriarResposta(Usuario usuario, string refreshToken, DateTime sessaoExpiraEm) => new(
        tokens.EmitirJwt(usuario, sessaoExpiraEm),
        "Bearer",
        (int)JwtOpcoes.Validade.TotalSeconds,
        refreshToken,
        sessaoExpiraEm);
}
