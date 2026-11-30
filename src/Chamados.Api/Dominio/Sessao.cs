namespace Chamados.Api.Dominio;

/// <summary>
/// Login ativo de um usuário. É a sessão que permite emitir novos JWTs de 15 minutos
/// sem pedir a senha de novo. Se ela for apagada, os JWTs dela param de funcionar. Só o hash do refresh token é guardado.
/// </summary>
public class Sessao
{
    // GUID é um identificador de 128 bits gerado sem consultar o banco. A versão 7 começa com a data e a
    // hora, então os novos valores ficam quase em ordem, o que ajuda o índice do banco.
    public Guid Id { get; set; } = Guid.CreateVersion7();
    // UsuarioId é a CHAVE ESTRANGEIRA, a coluna que guarda o id do usuário. Já Usuario, logo abaixo, é uma
    // PROPRIEDADE DE NAVEGAÇÃO: ela dá acesso ao objeto relacionado e não vira coluna.
    // "null!" avisa ao compilador que o EF Core vai preencher o valor. O "!" só evita o aviso: se a
    // navegação não for carregada, ela continua nula quando a API estiver rodando.
    public int UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;
    public required string TokenHash { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime ExpiraEm { get; set; }
}
