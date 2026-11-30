using Chamados.Api.Autenticacao;
using Microsoft.AspNetCore.Mvc;

namespace Chamados.Api.Controllers;

// Classe base dos controllers: o que está aqui vale para todos eles.
// [ApiController] responde 400 automaticamente se os dados forem inválidos e, no caso dos contratos
// de entrada deste projeto, lê o objeto do corpo (JSON) da requisição.
// ControllerBase dá acesso a User, Request, Response e a métodos como NoContent().
[ApiController]
public abstract class ApiController : ControllerBase
{
    // "User" contém as claims (informações) do usuário, preenchidas durante a autenticação.
    // O "!" avisa ao compilador que o valor não será nulo: as rotas que usam UsuarioId exigem login, e a API só
    // aceita um JWT que tenha o id (veja ConfiguracaoJwtBearer.cs).
    /// <summary>Id do usuário logado, lido do JWT já validado.</summary>
    protected long UsuarioId => long.Parse(User.FindFirst(ClaimsJwt.UsuarioId)!.Value);
}
