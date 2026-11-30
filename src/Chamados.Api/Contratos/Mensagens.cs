namespace Chamados.Api.Contratos;

// "const" é um valor fixo, definido na compilação. Atributos só aceitam esse tipo de valor. Por isso,
// estas mensagens são const, e não "static readonly".
public static class Mensagens
{
    public const string Obrigatorio = "O campo {0} é obrigatório.";
    public const string Tamanho = "O campo {0} deve ter no máximo {1} caracteres.";
    public const string Opcao = "Valor inválido para o campo {0}.";
}
