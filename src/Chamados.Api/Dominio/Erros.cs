namespace Chamados.Api.Dominio;

// EXCEÇÕES interrompem o método e sobem até encontrar um "catch" ou, nesta API, o TratadorDeErros.cs,
// que define o status HTTP. Assim, as classes do domínio não precisam saber nada sobre HTTP.
//
// "abstract": não dá para criar um objeto desta classe, só de classes que herdam dela.
// ": Exception(mensagem)" é HERANÇA: a classe é um tipo de Exception e passa a mensagem para ela.
// "(string mensagem)" ao lado do nome é um CONSTRUTOR PRIMÁRIO, uma forma curta de declarar o
// construtor.
/// <summary>Base dos erros esperados. A mensagem é exibida ao cliente da API.</summary>
public abstract class ErroEsperadoException(string mensagem) : Exception(mensagem);

/// <summary>A operação é válida, mas uma regra de negócio a impede (422).</summary>
public sealed class RegraVioladaException(string mensagem) : ErroEsperadoException(mensagem);

/// <summary>O estado atual do registro conflita com o pedido (409).</summary>
public sealed class ConflitoException(string mensagem) : ErroEsperadoException(mensagem);

/// <summary>O registro não existe (404).</summary>
public sealed class NaoEncontradoException(string mensagem) : ErroEsperadoException(mensagem);

/// <summary>Login ou sessão inválidos (401).</summary>
public sealed class NaoAutenticadoException(string mensagem) : ErroEsperadoException(mensagem);
