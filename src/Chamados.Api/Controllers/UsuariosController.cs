using System.ComponentModel;
using Chamados.Api.Contratos;
using Chamados.Api.Dados;
using Chamados.Api.Dominio;
using Chamados.Api.Infra;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Chamados.Api.Controllers;

[Route("usuarios")]
[RespostaErro(401, Erros.Jwt)]
[RespostaErro(403, Erros.Perfil)]
// Só gestores acessam este controller. Quem não fez login recebe 401, e quem tem outro perfil, 403.
// "Role" é o nome do .NET para perfil. ConfiguracaoJwtBearer.cs define qual claim contém esse valor.
[Authorize(Roles = nameof(Perfil.Gestor))]
public class UsuariosController(AppDbContext db, ILogger<UsuariosController> logger) : ApiController
{
    [HttpGet]
    [EndpointSummary("Listar usuários")]
    [EndpointDescription("Só o gestor. A lista vem em ordem de nome.")]
    [ProducesResponseType<PaginaResposta<UsuarioResposta>>(StatusCodes.Status200OK, Description = "Página de usuários.")]
    [RespostaErro(400, Erros.Validacao)]
    public async Task<PaginaResposta<UsuarioResposta>> Listar([FromQuery] UsuarioFiltro filtro, CancellationToken ct)
    {
        // AsNoTracking desliga o acompanhamento de mudanças, o que economiza memória em consultas só de
        // leitura. Cada "if" abaixo pode acrescentar um WHERE. O SQL só é executado em PaginarAsync.
        var consulta = db.Usuarios.AsNoTracking();
        if (filtro.Perfil is { } perfil) consulta = consulta.Where(u => u.Perfil == perfil);
        if (filtro.Ativo is { } ativo) consulta = consulta.Where(u => u.Ativo == ativo);

        return await consulta
            .OrderBy(u => u.Nome).ThenBy(u => u.Id)
            .Select(UsuarioResposta.Projecao)
            .PaginarAsync(filtro, ct);
    }

    // "{id:int}" lê o id da URL e exige um número inteiro. Para /usuarios/abc, a API responde 404.
    [HttpPatch("{id:int}")]
    [EndpointSummary("Alterar perfil ou situação")]
    [EndpointDescription("Só o gestor, exceto na própria conta. A mudança vale já na próxima requisição do usuário. Desativar o usuário encerra as sessões dele.")]
    [ProducesResponseType<UsuarioResposta>(StatusCodes.Status200OK, Description = "Usuário alterado.")]
    [RespostaErro(400, Erros.Validacao)]
    [RespostaErro(404, "Usuário não encontrado.")]
    [RespostaErro(422, "O gestor tentou alterar a própria conta.")]
    public async Task<ActionResult<UsuarioResposta>> Alterar(
        [Description("Identificador do usuário.")] int id, AlterarUsuarioRequisicao dados, CancellationToken ct)
    {
        // Evita que o sistema fique sem gestor porque alguém alterou a própria conta.
        if (id == UsuarioId)
            throw new RegraVioladaException("Você não pode alterar o próprio perfil ou situação.");

        // FindAsync busca pela chave primária. Se o DbContext já estiver acompanhando o objeto, nem consulta o
        // banco. "??" usa o valor da direita se o da esquerda for nulo. Aqui, isso lança a exceção.
        var usuario = await db.Usuarios.FindAsync([id], ct)
            ?? throw new NaoEncontradoException("Usuário não encontrado.");

        // Não é preciso chamar um "Update": como o EF Core acompanha este usuário, SaveChangesAsync percebe o
        // que mudou e faz o UPDATE só dessas colunas.
        usuario.Perfil = dados.Perfil ?? usuario.Perfil;
        usuario.Ativo = dados.Ativo ?? usuario.Ativo;
        await db.SaveChangesAsync(ct);

        // Apaga as sessões para que, se for reativado, o usuário tenha que fazer login de novo.
        if (!usuario.Ativo)
            // ExecuteDeleteAsync faz o DELETE direto no banco, sem carregar os registros nem precisar de
            // SaveChangesAsync.
            await db.Sessoes.Where(s => s.UsuarioId == id).ExecuteDeleteAsync(ct);

        // LOG ESTRUTURADO: {UsuarioId} não é interpolação, pois não há $ antes das aspas. Cada valor vira um
        // campo separado no JSON do log, o que permite buscar, por exemplo, por UsuarioId = 5.
        logger.LogInformation(
            "Usuário {UsuarioId} alterado por {GestorId}: perfil {Perfil}, ativo {Ativo}",
            id, UsuarioId, usuario.Perfil, usuario.Ativo);
        return UsuarioResposta.De(usuario);
    }
}
