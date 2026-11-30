namespace Chamados.Api.Dominio;

// ENTIDADE: uma classe que o Entity Framework Core (EF Core) salva no banco. Cada objeto é uma linha
// da tabela "usuarios", e cada propriedade é uma coluna.
public class Usuario
{
    // "{ get; set; }" cria uma PROPRIEDADE, que pode ser lida (get) e alterada (set).
    // Pelo nome "Id", o EF Core sabe que esta é a chave primária. O valor é gerado pelo banco.
    // "long" é um inteiro de 64 bits e corresponde ao bigint do PostgreSQL.
    public long Id { get; set; }
    // "required" obriga quem cria o objeto a preencher a propriedade: new Usuario { Nome = ..., Email = ... }.
    // Se ela for esquecida, o código não compila.
    public required string Nome { get; set; }
    public required string Email { get; set; }
    // A senha nunca é guardada, só o HASH: o resultado de um cálculo feito para não ser revertido.
    // No login, a API verifica se a senha digitada corresponde ao hash salvo.
    public string SenhaHash { get; set; } = "";
    // "= Perfil.Solicitante" define o valor inicial. O primeiro "Perfil" é o tipo, e o segundo, o nome
    // da propriedade. O C# permite que os dois sejam iguais.
    public Perfil Perfil { get; set; } = Perfil.Solicitante;
    public bool Ativo { get; set; } = true;

    // "static" indica que o método pertence à classe, e não a um objeto: Usuario.NormalizarEmail(email).
    // "=>" é a forma curta de escrever um método que só retorna uma expressão.
    // ToLowerInvariant ignora o idioma do servidor, então o resultado é igual em qualquer máquina.
    public static string NormalizarEmail(string email) => email.Trim().ToLowerInvariant();
}
