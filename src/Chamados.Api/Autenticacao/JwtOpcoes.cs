using System.ComponentModel.DataAnnotations;

namespace Chamados.Api.Autenticacao;

// Classe de opções: cada propriedade recebe o valor de mesmo nome da seção "Jwt" da configuração.
// Por exemplo, a variável de ambiente Jwt__Chave preenche a propriedade Chave. Quem precisa destes
// valores pede IOptions<JwtOpcoes> no construtor e os lê em ".Value".
public class JwtOpcoes
{
    public const string Secao = "Jwt";

    // "static readonly" é definido uma vez, quando a API está rodando, e não muda mais. Não pode ser const
    // porque TimeSpan não é um tipo aceito em constantes.
    /// <summary>Validade do JWT. É fixa no código para que nenhum ambiente a aumente por engano.</summary>
    public static readonly TimeSpan Validade = TimeSpan.FromMinutes(15);

    [Required(ErrorMessage = "Defina Jwt__Chave.")]
    [MinLength(32, ErrorMessage = "Jwt__Chave precisa ter pelo menos 32 caracteres.")]
    public string Chave { get; set; } = "";

    [Required]
    public string Emissor { get; set; } = "chamados-api";

    [Required]
    public string Audiencia { get; set; } = "chamados-api";

    /// <summary>Tempo máximo de login. Depois disso, o usuário informa a senha de novo.</summary>
    [Range(1, 720)]
    public int SessaoHoras { get; set; } = 8;
}
