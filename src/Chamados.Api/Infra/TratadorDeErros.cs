using Chamados.Api.Autenticacao;
using Chamados.Api.Dominio;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Chamados.Api.Infra;

// Centraliza o tratamento de erros, então os controllers não precisam de try/catch. O middleware
// UseExceptionHandler chama esta classe quando uma exceção não é tratada.
/// <summary>Converte exceções em respostas no formato Problem Details.</summary>
public class TratadorDeErros(IProblemDetailsService problemas, ILogger<TratadorDeErros> logger) : IExceptionHandler
{
    // DICIONÁRIO: guarda pares de chave e valor. Aqui, a chave é o status HTTP, e o valor é o título.
    // "new()" não repete o tipo porque ele já está na declaração.
    private static readonly Dictionary<int, string> Titulos = new()
    {
        [400] = "Dados inválidos",
        [401] = "Não autenticado",
        [403] = "Acesso negado",
        [404] = "Não encontrado",
        [405] = "Método não permitido",
        [409] = "Conflito",
        [415] = "Formato não suportado",
        [422] = "Regra de negócio violada",
        [500] = "Erro interno",
    };

    // Retorna true se o erro foi tratado. ValueTask é uma alternativa à Task que pode economizar memória
    // quando o resultado já está pronto. No dia a dia, prefira Task.
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception erro, CancellationToken ct)
    {
        // Este switch escolhe pelo TIPO da exceção e retorna uma TUPLA, que é um grupo de valores. Ela é
        // separada nas variáveis "status" e "detalhe". Nos erros inesperados (_), a resposta usa uma mensagem
        // genérica, para não expor detalhes internos. O erro completo vai só para o log.
        var (status, detalhe) = erro switch
        {
            NaoAutenticadoException => (401, erro.Message),
            NaoEncontradoException => (404, erro.Message),
            ConflitoException => (409, erro.Message),
            RegraVioladaException => (422, erro.Message),
            BadHttpRequestException requisicao => (requisicao.StatusCode, "A requisição é inválida."),
            _ => (500, "Ocorreu um erro inesperado. Informe o traceId ao suporte."),
        };

        if (status == 500)
            logger.LogError(erro, "Erro não tratado em {Metodo} {Rota}", http.Request.Method, http.Request.Path);

        http.Response.StatusCode = status;
        return await problemas.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails { Status = status, Detail = detalhe },
        });
    }

    /// <summary>Aplicado a todas as respostas de erro, inclusive as geradas pelo framework.</summary>
    public static void Personalizar(ProblemDetailsContext contexto)
    {
        var problema = contexto.ProblemDetails;
        // TryGetValue procura a chave e retorna true se ela existir. O valor encontrado vai para "titulo".
        if (problema.Status is { } status && Titulos.TryGetValue(status, out var titulo))
            problema.Title = titulo;

        // Sem detalhe, o 401 veio da validação do JWT, e não do login.
        if (problema is not { Status: 401, Detail: null })
            return;

        if (contexto.HttpContext.Items.ContainsKey(ConfiguracaoJwtBearer.ItemTokenExpirado))
        {
            problema.Detail = "O JWT expirou (validade de 15 minutos). Renove em POST /auth/refresh.";
            problema.Extensions["codigo"] = ConfiguracaoJwtBearer.ItemTokenExpirado;
        }
        else if (contexto.HttpContext.Items.ContainsKey(ConfiguracaoJwtBearer.ItemSessaoEncerrada))
        {
            problema.Detail = "A sessão foi encerrada ou o usuário foi desativado. Faça login em POST /auth/login.";
            problema.Extensions["codigo"] = ConfiguracaoJwtBearer.ItemSessaoEncerrada;
        }
        else
        {
            problema.Detail = "Envie um JWT válido, obtido em POST /auth/login.";
            problema.Extensions["codigo"] = "token_invalido";
        }
    }
}
