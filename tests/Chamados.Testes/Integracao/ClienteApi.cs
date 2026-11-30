using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Chamados.Api.Contratos;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Chamados.Testes.Integracao;

/// <summary>Usuário logado. Os testes terminam bem antes de o JWT expirar, então ele não é renovado.</summary>
public sealed class ClienteApi
{
    private readonly HttpClient _http;

    // Um construtor não pode usar await. Por isso, ele é privado, e o método estático EntrarAsync faz o
    // login antes de criar o objeto.
    private ClienteApi(HttpClient http, TokenResposta tokens)
    {
        _http = http;
        Tokens = tokens;
        UsuarioId = long.Parse(new JsonWebToken(tokens.Token).Subject);
    }

    public TokenResposta Tokens { get; }
    public long UsuarioId { get; }

    public static async Task<ClienteApi> EntrarAsync(HttpClient http, string email, string senha)
    {
        var resposta = await http.PostAsJsonAsync("/auth/login", new { email, senha });
        return new ClienteApi(http, await resposta.LerAsync<TokenResposta>());
    }

    public Task<HttpResponseMessage> GetAsync(string rota) => EnviarAsync(HttpMethod.Get, rota);
    public Task<HttpResponseMessage> PostAsync(string rota, object corpo) => EnviarAsync(HttpMethod.Post, rota, corpo);
    public Task<HttpResponseMessage> PatchAsync(string rota, object corpo) => EnviarAsync(HttpMethod.Patch, rota, corpo);

    private Task<HttpResponseMessage> EnviarAsync(HttpMethod metodo, string rota, object? corpo = null) =>
        _http.EnviarComTokenAsync(metodo, rota, Tokens.Token, corpo);
}

// Métodos de extensão que acrescentam funções a HttpClient e HttpResponseMessage nestes testes.
public static class HttpExtensoes
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<HttpResponseMessage> EnviarComTokenAsync(
        this HttpClient http, HttpMethod metodo, string rota, string token, object? corpo = null)
    {
        // "using var" descarta o objeto no fim do método, mesmo se ocorrer um erro. Funciona com tipos que
        // implementam IDisposable. É diferente do "using" do início do arquivo, que importa namespaces.
        using var requisicao = new HttpRequestMessage(metodo, rota);
        requisicao.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (corpo is not null)
            requisicao.Content = JsonContent.Create(corpo);
        return await http.SendAsync(requisicao);
    }

    // Método genérico: quem chama escolhe o tipo da resposta, como em LerAsync<UsuarioResposta>(). O
    // parâmetro "esperado" tem um valor padrão e só precisa ser informado se não for 200 (OK).
    /// <summary>Confere o status e mostra o corpo da resposta se ele for diferente do esperado.</summary>
    public static async Task<T> LerAsync<T>(
        this HttpResponseMessage resposta, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        var texto = await resposta.Content.ReadAsStringAsync();
        Assert.True(resposta.StatusCode == esperado, $"Esperado {esperado}, veio {resposta.StatusCode}: {texto}");
        return JsonSerializer.Deserialize<T>(texto, Json)!;
    }

    /// <summary>Confere o status e o formato Problem Details.</summary>
    public static async Task<JsonElement> LerProblemaAsync(this HttpResponseMessage resposta, HttpStatusCode esperado)
    {
        var problema = await resposta.LerAsync<JsonElement>(esperado);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType?.MediaType);
        Assert.Equal((int)esperado, problema.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(problema.GetProperty("title").GetString()));
        return problema;
    }
}
