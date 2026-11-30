using Microsoft.AspNetCore.Mvc;

namespace Chamados.Api.Infra;

// Atributo próprio, usado como [RespostaErro(404, "...")]. Ele herda de ProducesResponseType, que o
// ASP.NET já usa para documentar respostas. Só muda a documentação, e não o funcionamento da API.
// AttributeUsage define onde o atributo pode ser usado e, com AllowMultiple, permite repeti-lo.
// ": base(...)" chama o construtor da classe base.
/// <summary>Documenta no OpenAPI um erro em Problem Details. O 400 também lista os campos inválidos.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RespostaErroAttribute : ProducesResponseTypeAttribute
{
    public RespostaErroAttribute(int status, string descricao)
        : base(
            status == StatusCodes.Status400BadRequest ? typeof(ValidationProblemDetails) : typeof(ProblemDetails),
            status,
            "application/problem+json") => Description = descricao;
}

/// <summary>Descrições de erro usadas em mais de uma rota.</summary>
public static class Erros
{
    public const string Validacao = "Dados inválidos. O campo errors mostra o que corrigir.";
    public const string Jwt = "JWT ausente, inválido ou expirado, sessão encerrada ou usuário desativado. Se codigo for token_expirado, renove em /auth/refresh. Nos outros casos, faça login.";
    public const string Perfil = "O perfil do usuário logado não permite esta ação.";
}
