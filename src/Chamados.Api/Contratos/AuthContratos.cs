using System.ComponentModel.DataAnnotations;

namespace Chamados.Api.Contratos;

// CONTRATOS, também chamados de DTOs (Data Transfer Objects), definem o JSON que entra e sai da API.
// Eles ficam separados das entidades por dois motivos:
//   1. O cliente só envia o que permitimos. Como não há "Perfil" neste cadastro, ninguém consegue se
//      cadastrar como gestor. Aceitar campos demais é uma falha conhecida como "mass assignment".
//   2. A resposta só mostra o que escolhemos. Por isso, SenhaHash nunca sai da API.
//
// RECORD é um tipo feito para guardar dados. Só com os parâmetros entre parênteses, ele já cria o
// construtor, as propriedades, que não mudam depois da criação, e a comparação por valor: dois
// records do mesmo tipo e com os mesmos dados são iguais.
//
// Os [colchetes] são ATRIBUTOS, informações que o .NET lê enquanto a API roda. Os de validação
// ([Required], [StringLength]...) são conferidos antes de o método do controller ser chamado. Se algo
// estiver errado, o [ApiController] responde 400 automaticamente.
// Nas mensagens, {0} é o nome do campo e {1} é o limite.
/// <summary>Cadastro de um solicitante.</summary>
/// <param name="Nome">Nome completo, com até 120 caracteres.</param>
/// <param name="Email">E-mail único, com até 200 caracteres. Maiúsculas e minúsculas não fazem diferença.</param>
/// <param name="Senha">Senha com 8 a 128 caracteres. Só o hash é guardado.</param>
public record RegistrarRequisicao(
    [Required(ErrorMessage = Mensagens.Obrigatorio)]
    [StringLength(120, ErrorMessage = Mensagens.Tamanho)]
    string Nome,

    [Required(ErrorMessage = Mensagens.Obrigatorio)]
    [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
    [StringLength(200, ErrorMessage = Mensagens.Tamanho)]
    string Email,

    [Required(ErrorMessage = Mensagens.Obrigatorio)]
    [StringLength(128, MinimumLength = 8, ErrorMessage = "A senha deve ter entre {2} e {1} caracteres.")]
    string Senha);

/// <summary>Credenciais de acesso.</summary>
/// <param name="Email">E-mail cadastrado.</param>
/// <param name="Senha">Senha do usuário.</param>
public record LoginRequisicao(
    [Required(ErrorMessage = Mensagens.Obrigatorio)]
    [StringLength(200, ErrorMessage = Mensagens.Tamanho)]
    string Email,

    [Required(ErrorMessage = Mensagens.Obrigatorio)]
    [StringLength(128, ErrorMessage = Mensagens.Tamanho)]
    string Senha);

/// <summary>Identifica a sessão que será renovada ou encerrada.</summary>
/// <param name="RefreshToken">Refresh token recebido no login.</param>
public record RefreshRequisicao(
    [Required(ErrorMessage = Mensagens.Obrigatorio)]
    [StringLength(200, ErrorMessage = Mensagens.Tamanho)]
    string RefreshToken);

/// <summary>Tokens da sessão do usuário logado.</summary>
/// <param name="Token">JWT enviado no cabeçalho Authorization.</param>
/// <param name="Tipo">Sempre "Bearer".</param>
/// <param name="ExpiraEmSegundos">Validade do JWT em segundos: sempre 900 (15 minutos).</param>
/// <param name="RefreshToken">Usado só em /auth/refresh e /auth/logout.</param>
/// <param name="SessaoExpiraEm">Quando será preciso informar a senha de novo (UTC).</param>
public record TokenResposta(
    string Token, string Tipo, int ExpiraEmSegundos, string RefreshToken, DateTime SessaoExpiraEm);
