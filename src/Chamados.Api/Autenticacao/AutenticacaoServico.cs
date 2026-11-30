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
//   Refresh token: vale até 8 horas e só é enviado para renovar o JWT ou sair.
public class AutenticacaoServico(
    AppDbContext db,
    IPasswordHasher<Usuario> hasher,
    TokenServico tokens,
    IOptions<JwtOpcoes> opcoes,
    TimeProvider relogio,
    ILogger<AutenticacaoServico> logger)
{
    // Usado quando o e-mail não existe, para que a resposta leve o mesmo tempo
    // e não revele quais e-mails estão cadastrados.
    private static readonly Usuario UsuarioFicticio = new() { Nome = "", Email = "" };
    private static readonly string HashFicticio =
        new PasswordHasher<Usuario>().HashPassword(UsuarioFicticio, Guid.NewGuid().ToString());

    public async Task<Usuario> RegistrarAsync(RegistrarRequisicao dados, CancellationToken ct)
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
        var usuario = await db.Usuarios.SingleOrDefaultAsync(u => u.Email == email, ct);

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
            usuario.SenhaHash = hasher.HashPassword(usuario, dados.Senha);

        var agora = relogio.GetUtcNow().UtcDateTime;
        await db.Sessoes.Where(s => s.UsuarioId == usuario.Id && s.ExpiraEm <= agora).ExecuteDeleteAsync(ct);

        var refreshToken = TokenServico.GerarRefreshToken();
        var sessao = new Sessao
        {
            UsuarioId = usuario.Id,
            TokenHash = TokenServico.CalcularHash(refreshToken),
            CriadoEm = agora,
            ExpiraEm = agora.AddHours(opcoes.Value.SessaoHoras),
        };
        db.Sessoes.Add(sessao);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Usuário {UsuarioId} entrou na sessão {SessaoId}", usuario.Id, sessao.Id);
        return CriarResposta(usuario, sessao, refreshToken);
    }

    /// <summary>
    /// Emite outro JWT enquanto o usuário estiver logado, com os dados atuais dele.
    /// </summary>
    public async Task<TokenResposta> RenovarAsync(string refreshToken, CancellationToken ct)
    {
        var hash = TokenServico.CalcularHash(refreshToken);
        var agora = relogio.GetUtcNow().UtcDateTime;
        // Include carrega também o usuário da sessão, usando um JOIN. Sem ele, sessao.Usuario seria nulo.
        var sessao = await db.Sessoes.AsNoTracking()
            .Include(s => s.Usuario)
            .SingleOrDefaultAsync(s => s.TokenHash == hash && s.ExpiraEm > agora && s.Usuario.Ativo, ct)
            ?? throw new NaoAutenticadoException("Sessão encerrada ou expirada. Faça login novamente.");

        return CriarResposta(sessao.Usuario, sessao, refreshToken);
    }

    /// <summary>
    /// Retorna o perfil atual do usuário, ou nulo se a sessão acabou ou o usuário foi desativado.
    /// É chamado em toda requisição com JWT.
    /// </summary>
    public Task<Perfil?> BuscarPerfilAtualAsync(Guid sessaoId, int usuarioId, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        // Consulta rápida: busca a sessão pela chave primária e retorna só o perfil. Se nenhuma sessão atender
        // a todas as condições, o resultado é nulo. A conversão para "Perfil?" é essencial: sem ela, o
        // resultado vazio seria Solicitante, o valor 0 do enum, e o acesso seria liberado por engano.
        return db.Sessoes
            .Where(s => s.Id == sessaoId && s.UsuarioId == usuarioId && s.ExpiraEm > agora && s.Usuario.Ativo)
            .Select(s => (Perfil?)s.Usuario.Perfil)
            .SingleOrDefaultAsync(ct);
    }

    public async Task SairAsync(string refreshToken, CancellationToken ct)
    {
        var hash = TokenServico.CalcularHash(refreshToken);
        await db.Sessoes.Where(s => s.TokenHash == hash).ExecuteDeleteAsync(ct);
    }

    private TokenResposta CriarResposta(Usuario usuario, Sessao sessao, string refreshToken) => new(
        tokens.EmitirJwt(usuario, sessao.Id),
        "Bearer",
        (int)JwtOpcoes.Validade.TotalSeconds,
        refreshToken,
        sessao.ExpiraEm);
}
