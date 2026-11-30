using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using Chamados.Api.Dominio;
using Microsoft.AspNetCore.Mvc;

namespace Chamados.Api.Contratos;

// Herda Pagina e Tamanho de PaginacaoFiltro. [FromQuery] lê o valor da URL: /usuarios?perfil=Tecnico.
// "Perfil?" e "bool?" aceitam nulo, que aqui significa "não filtrar por este campo".
public class UsuarioFiltro : PaginacaoFiltro
{
    [FromQuery(Name = "perfil")]
    [Description("Mostra só usuários com este perfil.")]
    public Perfil? Perfil { get; set; }

    [FromQuery(Name = "ativo")]
    [Description("true mostra só os ativos e false, só os desativados.")]
    public bool? Ativo { get; set; }
}

/// <summary>Envie ao menos um campo. Os omitidos não mudam.</summary>
/// <param name="Perfil">Novo perfil.</param>
/// <param name="Ativo">Use false para desativar o usuário e true para reativá-lo.</param>
public record AlterarUsuarioRequisicao(
    [EnumDataType(typeof(Perfil), ErrorMessage = Mensagens.Opcao)]
    Perfil? Perfil,
    bool? Ativo) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext contexto)
    {
        if (Perfil is null && Ativo is null)
            yield return new ValidationResult("Informe o perfil ou a situação.", [nameof(Perfil), nameof(Ativo)]);
    }
}

/// <summary>Dados do usuário, sem a senha.</summary>
/// <param name="Id">Identificador do usuário.</param>
/// <param name="Nome">Nome completo.</param>
/// <param name="Email">E-mail em letras minúsculas.</param>
/// <param name="Perfil">Perfil de acesso.</param>
/// <param name="Ativo">Usuários desativados não podem entrar nem renovar o JWT.</param>
public record UsuarioResposta(long Id, string Nome, string Email, Perfil Perfil, bool Ativo)
{
    // PROJEÇÃO: define como transformar um Usuario em UsuarioResposta.
    // Uma Func<...> é código pronto para rodar. Já uma Expression<Func<...>> guarda a estrutura do código,
    // que o EF Core lê e converte em SQL. Assim, o SELECT busca só estas colunas, sem a senha_hash.
    public static readonly Expression<Func<Usuario, UsuarioResposta>> Projecao =
        u => new UsuarioResposta(u.Id, u.Nome, u.Email, u.Perfil, u.Ativo);

    // Faz a mesma conversão com um objeto que já está na memória. "new(...)" não repete o tipo porque o
    // compilador já sabe que o método retorna UsuarioResposta.
    public static UsuarioResposta De(Usuario u) => new(u.Id, u.Nome, u.Email, u.Perfil, u.Ativo);
}
