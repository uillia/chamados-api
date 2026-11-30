using System.Net;
using System.Text.Json;
using Chamados.Api.Contratos;
using Chamados.Api.Dominio;

namespace Chamados.Testes.Integracao;

public class UsuariosTestes(ApiFabrica api)
{
    [Theory]
    [InlineData(Perfil.Solicitante)]
    [InlineData(Perfil.Tecnico)]
    public async Task So_o_gestor_acessa(Perfil perfil)
    {
        var usuario = await api.CriarUsuarioAsync(perfil);

        await (await usuario.GetAsync("/usuarios")).LerProblemaAsync(HttpStatusCode.Forbidden);
        // Ninguém consegue se promover a gestor.
        await (await usuario.PatchAsync($"/usuarios/{usuario.UsuarioId}", new { perfil = "Gestor" }))
            .LerProblemaAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Lista_com_filtros_e_sem_dados_da_senha()
    {
        var gestor = await api.EntrarComoGestorAsync();
        var tecnico = await api.CriarUsuarioAsync(Perfil.Tecnico);
        await (await gestor.PatchAsync($"/usuarios/{tecnico.UsuarioId}", new { ativo = false }))
            .LerAsync<UsuarioResposta>();

        var resposta = await gestor.GetAsync("/usuarios?perfil=Tecnico&ativo=false&tamanho=100");
        var pagina = await resposta.LerAsync<PaginaResposta<UsuarioResposta>>();

        // Outros testes usam o mesmo banco, então conferimos o filtro, e não a quantidade de usuários.
        Assert.Contains(pagina.Itens, u => u.Id == tecnico.UsuarioId);
        Assert.All(pagina.Itens, u => Assert.True(u is { Perfil: Perfil.Tecnico, Ativo: false }));
        Assert.DoesNotContain(
            "senha",
            await resposta.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Lista_com_paginacao()
    {
        var gestor = await api.EntrarComoGestorAsync();
        await api.CriarUsuarioAsync(Perfil.Solicitante);

        var pagina = await (await gestor.GetAsync("/usuarios?pagina=2&tamanho=1"))
            .LerAsync<PaginaResposta<UsuarioResposta>>();

        Assert.Single(pagina.Itens);
        Assert.Equal((2, 1), (pagina.Pagina, pagina.Tamanho));
        Assert.True(pagina.Total >= 2);
        Assert.Equal(pagina.Total, pagina.TotalPaginas);
    }

    [Theory]
    [InlineData("/usuarios?pagina=0")]
    [InlineData("/usuarios?tamanho=101")]
    [InlineData("/usuarios?perfil=Inexistente")]
    public async Task Filtro_invalido_retorna_400(string rota)
    {
        var gestor = await api.EntrarComoGestorAsync();

        await (await gestor.GetAsync(rota)).LerProblemaAsync(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"perfil":"Inexistente"}""")]
    [InlineData("""{"perfil":1}""")]
    public async Task Alteracao_invalida_retorna_400(string json)
    {
        var gestor = await api.EntrarComoGestorAsync();
        var usuario = await api.CriarUsuarioAsync(Perfil.Solicitante);
        var corpo = JsonSerializer.Deserialize<JsonElement>(json);

        await (await gestor.PatchAsync($"/usuarios/{usuario.UsuarioId}", corpo))
            .LerProblemaAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Usuario_inexistente_retorna_404()
    {
        var gestor = await api.EntrarComoGestorAsync();

        await (await gestor.PatchAsync($"/usuarios/{int.MaxValue}", new { ativo = false }))
            .LerProblemaAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Gestor_nao_altera_a_propria_conta()
    {
        var gestor = await api.EntrarComoGestorAsync();

        await (await gestor.PatchAsync($"/usuarios/{gestor.UsuarioId}", new { ativo = false }))
            .LerProblemaAsync(HttpStatusCode.UnprocessableEntity);
    }
}
