using System.Net.Http.Json;
using System.Text.Json;

namespace Chamados.Testes.Integracao;

/// <summary>Falha se uma rota, um parâmetro ou um campo novo ficar sem documentação no OpenAPI.</summary>
public class DocumentacaoTestes(ApiFabrica api)
{
    [Fact]
    public async Task OpenApi_documenta_rotas_parametros_respostas_e_campos()
    {
        // JsonElement permite percorrer um JSON sem criar classes para ele. GetProperty lança uma exceção se a
        // propriedade não existir. Já TryGetProperty apenas retorna false.
        var documento = await api.CreateClient().GetFromJsonAsync<JsonElement>(
            "/openapi/v1.json", TestContext.Current.CancellationToken);
        var faltas = new List<string>();
        var rotas = 0;

        foreach (var caminho in documento.GetProperty("paths").EnumerateObject())
        foreach (var operacao in caminho.Value.EnumerateObject())
        {
            rotas++;
            var nome = $"{operacao.Name.ToUpperInvariant()} {caminho.Name}";
            if (!TemTexto(operacao.Value, "summary")) faltas.Add($"{nome}: resumo");
            if (!TemTexto(operacao.Value, "description")) faltas.Add($"{nome}: descrição");

            var respostas = operacao.Value.GetProperty("responses").EnumerateObject().ToList();
            if (!respostas.Any(r => r.Name.StartsWith('2'))) faltas.Add($"{nome}: resposta de sucesso");
            if (operacao.Value.TryGetProperty("security", out _) && respostas.All(r => r.Name != "401"))
                faltas.Add($"{nome}: resposta 401");
            if (operacao.Value.TryGetProperty("requestBody", out _) && respostas.All(r => r.Name != "400"))
                faltas.Add($"{nome}: resposta 400");
            faltas.AddRange(respostas.Where(r => !TemTexto(r.Value, "description"))
                .Select(r => $"{nome}: descrição da resposta {r.Name}"));

            if (operacao.Value.TryGetProperty("parameters", out var parametros))
                faltas.AddRange(parametros.EnumerateArray().Where(p => !TemTexto(p, "description"))
                    .Select(p => $"{nome}: parâmetro {p.GetProperty("name")}"));
        }

        foreach (var esquema in documento.GetProperty("components").GetProperty("schemas").EnumerateObject())
        {
            // Os campos de Problem Details são definidos pelo framework e explicados em docs/API.md.
            if (esquema.Name.EndsWith("ProblemDetails") ||
                !esquema.Value.TryGetProperty("properties", out var campos))
                continue;

            faltas.AddRange(campos.EnumerateObject().Where(c => !CampoDescrito(c.Value))
                .Select(c => $"{esquema.Name}: campo {c.Name}"));
        }

        Assert.Equal(6, rotas);
        Assert.True(faltas.Count == 0, "Falta documentar:\n" + string.Join('\n', faltas));
    }

    /// <summary>Em campos que aceitam nulo e apontam para outro esquema, a descrição fica dentro do oneOf.</summary>
    private static bool CampoDescrito(JsonElement campo) =>
        TemTexto(campo, "description") ||
        (campo.TryGetProperty("oneOf", out var opcoes) &&
            opcoes.EnumerateArray().Any(o => TemTexto(o, "description")));

    private static bool TemTexto(JsonElement elemento, string propriedade) =>
        elemento.TryGetProperty(propriedade, out var valor) && !string.IsNullOrWhiteSpace(valor.GetString());
}
