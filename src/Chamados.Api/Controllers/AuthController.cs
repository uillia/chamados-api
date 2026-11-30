using Chamados.Api.Autenticacao;
using Chamados.Api.Contratos;
using Chamados.Api.Infra;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Chamados.Api.Controllers;

// O controller cuida do HTTP: recebe os dados, chama quem faz o trabalho e devolve a resposta. Aqui, a
// lógica fica em AutenticacaoServico, recebido por injeção de dependência no construtor primário.
//
// [Route("auth")] + [HttpPost("login")] = POST /auth/login.
// [AllowAnonymous] libera estas rotas do login exigido por padrão em Program.cs.
// [ResponseCache(NoStore = true)] pede que as respostas não sejam guardadas em cache, porque elas
// podem conter tokens.
[Route("auth")]
[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AuthController(AutenticacaoServico autenticacao) : ApiController
{
    [HttpPost("register")]
    [EndpointSummary("Cadastrar solicitante")]
    [EndpointDescription("Rota pública. Cria sempre um Solicitante. Depois, só o gestor pode mudar o perfil.")]
    [RespostaErro(400, Erros.Validacao)]
    [RespostaErro(409, "O e-mail já está cadastrado.")]
    [ProducesResponseType<UsuarioResposta>(StatusCodes.Status201Created, Description = "Usuário cadastrado.")]
    // "async Task<T>" é um método assíncrono que, quando termina, entrega um T.
    // IActionResult aceita qualquer resposta HTTP. ActionResult<T>, usado abaixo, aceita um T (status 200)
    // ou outra resposta HTTP.
    // O CancellationToken avisa se o cliente desistiu da requisição. Se isso acontecer, as operações que
    // recebem o "ct" podem ser canceladas.
    public async Task<IActionResult> Registrar(RegistrarRequisicao dados, CancellationToken ct)
    {
        var usuario = await autenticacao.RegistrarUsuarios(dados, ct);
        return StatusCode(StatusCodes.Status201Created, UsuarioResposta.De(usuario));
    }

    [HttpPost("login")]
    [EndpointSummary("Entrar")]
    [ProducesResponseType<TokenResposta>(StatusCodes.Status200OK, Description = "Login aceito.")]
    [RespostaErro(400, Erros.Validacao)]
    [RespostaErro(401, "E-mail ou senha inválidos, ou usuário desativado.")]
    [EndpointDescription("Retorna um JWT válido por 15 minutos e o refresh token, que vale até o fim da sessão.")]
    public async Task<ActionResult<TokenResposta>> Entrar(LoginRequisicao dados, CancellationToken ct) =>
        await autenticacao.EntrarAsync(dados, ct);

    [HttpPost("refresh")]
    [EndpointSummary("Renovar o JWT")]
    [ProducesResponseType<TokenResposta>(StatusCodes.Status200OK, Description = "Novo JWT de 15 minutos. O refresh token continua o mesmo.")]
    [RespostaErro(400, Erros.Validacao)]
    [RespostaErro(401, "Refresh token inválido ou vencido, ou usuário desativado. Faça login de novo.")]
    [EndpointDescription("Emite outro JWT de 15 minutos enquanto o refresh token valer e o usuário estiver ativo.")]
    public async Task<ActionResult<TokenResposta>> Renovar(RefreshRequisicao dados, CancellationToken ct) =>
        await autenticacao.RenovarAsync(dados.RefreshToken, ct);

    [HttpPost("logout")]
    [EndpointSummary("Sair")]
    [RespostaErro(400, Erros.Validacao)]
    [EndpointDescription("O cliente deve apagar o JWT e o refresh token. A API não guarda os tokens nem os cancela: eles valem até vencer.")]
    [ProducesResponseType(StatusCodes.Status204NoContent, Description = "O cliente já pode apagar os tokens. A resposta é a mesma se o refresh token for inválido.")]
    // Não há nada para apagar no servidor. A rota continua existindo para não quebrar quem já a usa, e o
    // corpo da requisição ainda é validado.
    public IActionResult Sair(RefreshRequisicao dados) => NoContent();
}
