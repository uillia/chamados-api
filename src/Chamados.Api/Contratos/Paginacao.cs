using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Chamados.Api.Contratos;

public class PaginacaoFiltro
{
    [FromQuery(Name = "pagina")]
    [Description("Número da página, a partir de 1. O padrão é 1.")]
    [Range(1, 1_000_000, ErrorMessage = "A página deve ficar entre {1} e {2}.")]
    public int Pagina { get; set; } = 1;

    [FromQuery(Name = "tamanho")]
    [Description("Itens por página, de 1 a 100. O padrão é 20.")]
    [Range(1, 100, ErrorMessage = "O tamanho da página deve ficar entre {1} e {2}.")]
    public int Tamanho { get; set; } = 20;
}

// GENÉRICO: T é definido por quem usa o tipo. PaginaResposta<UsuarioResposta> tem uma lista
// de UsuarioResposta. Se a API ganhar outras listas, elas podem usar este mesmo tipo.
/// <summary>Uma página de resultados.</summary>
/// <param name="Itens">Itens desta página.</param>
/// <param name="Pagina">Número desta página.</param>
/// <param name="Tamanho">Máximo de itens por página.</param>
/// <param name="Total">Total de itens encontrados com os filtros.</param>
public record PaginaResposta<T>(IReadOnlyList<T> Itens, int Pagina, int Tamanho, int Total)
{
    // "(double)" converte o número para que a divisão tenha casas decimais. Entre dois int, elas seriam
    // descartadas: 3 / 2 = 1. Math.Ceiling arredonda para cima, e "(int)" converte de volta.
    /// <summary>Total de páginas.</summary>
    public int TotalPaginas => (int)Math.Ceiling(Total / (double)Tamanho);
}

public static class PaginacaoExtensoes
{
    /// <summary>A consulta precisa chegar já ordenada.</summary>
    public static async Task<PaginaResposta<T>> PaginarAsync<T>(
        this IQueryable<T> consulta, PaginacaoFiltro filtro, CancellationToken ct)
    {
        // IQueryable é uma consulta que AINDA NÃO FOI EXECUTADA. Where, OrderBy e Select só a montam. O SQL é
        // executado em métodos como CountAsync, ToListAsync e SingleAsync.
        // Aqui são duas consultas: uma conta tudo, e a outra busca só a página. No SQL, Skip vira OFFSET, e
        // Take, LIMIT. É preciso ordenar antes, porque sem ORDER BY o banco não garante a ordem dos itens.
        var total = await consulta.CountAsync(ct);
        var itens = await consulta
            .Skip((filtro.Pagina - 1) * filtro.Tamanho)
            .Take(filtro.Tamanho)
            .ToListAsync(ct);
        return new PaginaResposta<T>(itens, filtro.Pagina, filtro.Tamanho, total);
    }
}
