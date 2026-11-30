using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Chamados.Api.Infra;

// Uma classe só pode herdar de UMA classe, mas pode implementar VÁRIAS interfaces. Esta implementa
// duas: uma altera o documento inteiro, e a outra, cada rota.
// Os dois métodos se chamam TransformAsync, mas têm parâmetros diferentes. Isso se chama SOBRECARGA.
/// <summary>Descreve o JWT no OpenAPI e o exige em todas as rotas que não são públicas.</summary>
public class SegurancaOpenApi : IOpenApiDocumentTransformer, IOpenApiOperationTransformer
{
    private const string Esquema = "Bearer";

    public Task TransformAsync(
        OpenApiDocument documento, OpenApiDocumentTransformerContext contexto, CancellationToken ct)
    {
        documento.Info = new OpenApiInfo
        {
            Title = "API de Chamados",
            Version = "v1",
            Description =
                "O JWT vale 15 minutos. Nesta página, basta executar POST /auth/login: " +
                "o token é enviado e renovado automaticamente. Para sair, recarregue a página ou use POST /auth/logout.",
        };
        // Sem servidor fixo, o Swagger usa o endereço em que foi aberto (necessário atrás do proxy do Render).
        documento.Servers = [];
        // "??=" só atribui o valor se a variável ainda for nula.
        documento.Components ??= new OpenApiComponents();
        documento.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        documento.Components.SecuritySchemes[Esquema] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "JWT de 15 minutos retornado por /auth/login e /auth/refresh.",
        };
        // A interface exige uma Task, mas não há nada para esperar. Por isso, retornamos uma já concluída.
        return Task.CompletedTask;
    }

    public Task TransformAsync(
        OpenApiOperation operacao, OpenApiOperationTransformerContext contexto, CancellationToken ct)
    {
        // OfType<T> mantém só os itens do tipo T. Se a rota não tiver [AllowAnonymous], ela exige JWT.
        if (!contexto.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
        {
            operacao.Security ??= [];
            operacao.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(Esquema, contexto.Document)] = [],
            });
        }
        return Task.CompletedTask;
    }
}
