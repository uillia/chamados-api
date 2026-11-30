// GUIA DE ESTUDO
// ==============
// Este é o ponto de entrada: a API começa a rodar aqui. O arquivo tem duas partes:
//   1. Antes de builder.Build(): registra os SERVIÇOS, ou seja, as classes que a API vai usar.
//   2. Depois de builder.Build(): monta o PIPELINE, o caminho que cada requisição percorre.
//
// Ordem sugerida de leitura:
//   1. Program.cs    visão geral (não se preocupe em entender tudo na primeira leitura)
//   2. Dominio/      C# puro: classes, enums e exceções. Comece por Enums.cs e
//                    Usuario.cs
//   3. Dados/        Entity Framework Core: como as classes viram tabelas (AppDbContext.cs)
//   4. Contratos/    formato e validação do JSON que entra e sai. Comece por AuthContratos.cs
//   5. Controllers/  rotas HTTP. Comece por AuthController.cs e depois veja UsuariosController.cs
//   6. Autenticacao/ senha, sessão e JWT. Comece por AutenticacaoServico.cs
//   7. Infra/        tratamento de erros e Swagger
//   8. tests/        testes de integração
//
// Caminho de uma requisição, por exemplo PATCH /usuarios/2:
//   middlewares -> JWT e sessão -> perfil (Authorize) -> validação do JSON -> UsuariosController
//   -> SaveChangesAsync (banco) -> resposta em JSON
//
// "using" permite usar os tipos de outro namespace sem escrever o nome completo. Os mais comuns, como
// System e System.Linq, já vêm incluídos por causa de ImplicitUsings (veja Directory.Build.props).
using System.Text.Json.Serialization;
using Chamados.Api.Autenticacao;
using Chamados.Api.Dados;
using Chamados.Api.Dominio;
using Chamados.Api.Infra;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.EntityFrameworkCore;

// Não há classe nem método Main aqui por causa das "top-level statements": o compilador cria os dois.
// O builder também carrega as configurações. Se uma chave se repetir, as variáveis de ambiente valem
// mais que o appsettings.json. Nelas, "__" separa os níveis: Jwt__Chave equivale a Jwt:Chave.
// "var" deixa o compilador descobrir o tipo, que continua fixo. Aqui, é WebApplicationBuilder.
var builder = WebApplication.CreateBuilder(args);
// Contêiner de INJEÇÃO DE DEPENDÊNCIA (DI). As classes pedem no construtor aquilo de que precisam,
// e o ASP.NET cria e entrega os objetos. Assim, elas não precisam criar as próprias dependências,
// e os testes podem usar outras no lugar.
var servicos = builder.Services;

// O Render informa a porta na variável PORT. Sem ela, vale a padrão da imagem (8080).
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } porta)
    // "is { Length: > 0 } porta" é um pattern matching. Ele verifica se o valor não é nulo e tem algum
    // caractere e, se for o caso, guarda-o na variável "porta". O $ antes das aspas cria uma string
    // interpolada: o que está entre chaves é substituído pelo valor.
    builder.WebHost.UseUrls($"http://+:{porta}");

// Logs estruturados: um JSON por linha. Cabeçalhos e corpos ficam de fora para não expor senhas e tokens.
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(o =>
{
    o.IncludeScopes = true;
    o.UseUtcTimestamp = true;
    o.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
});
// "o => { ... }" é uma LAMBDA, uma função sem nome. Aqui, ela recebe as opções (o) e as configura.
// O operador | combina os campos escolhidos, porque HttpLoggingFields é um enum de flags.
servicos.AddHttpLogging(o =>
{
    o.CombineLogs = true;
    o.LoggingFields = HttpLoggingFields.RequestMethod | HttpLoggingFields.RequestPath
        | HttpLoggingFields.ResponseStatusCode | HttpLoggingFields.Duration;
});

// Ao registrar um serviço, escolhemos quanto tempo cada objeto dura:
//   Singleton: um só para toda a aplicação. Precisa aceitar várias requisições ao mesmo tempo.
//   Scoped:    um por requisição. É o caso do DbContext.
//   Transient: um novo a cada vez que é pedido.
// Um Singleton não deve receber um Scoped no construtor, pois o manteria vivo além da requisição.
// TimeProvider é o relógio do .NET. Recebê-lo por DI permite usar outro horário nos testes.
servicos.AddSingleton(TimeProvider.System);
// Registra o DbContext como Scoped. "sp" (service provider) dá acesso aos outros serviços registrados.
// UseSnakeCaseNamingConvention faz SenhaHash virar a coluna senha_hash.
servicos.AddDbContext<AppDbContext>((sp, o) =>
{
    var conexao = ConexaoPostgres.Obter(sp.GetRequiredService<IConfiguration>());

    // As novas tentativas cobrem o tempo que o Neon leva para religar um banco suspenso.
    o.UseNpgsql(conexao, npgsql => npgsql.EnableRetryOnFailure())
        .UseSnakeCaseNamingConvention();
});

// Padrão OPTIONS: preenche a classe JwtOpcoes com a seção "Jwt" da configuração.
// Com ValidateOnStart, a API nem inicia se algo estiver errado, como uma chave curta demais.
servicos.AddOptions<JwtOpcoes>().BindConfiguration(JwtOpcoes.Secao).ValidateDataAnnotations().ValidateOnStart();
// Registro por INTERFACE: quem pedir IPasswordHasher<Usuario> recebe um PasswordHasher<Usuario>.
// A interface define o que pode ser feito, e a classe, como fazer.
servicos.AddSingleton<IPasswordHasher<Usuario>, PasswordHasher<Usuario>>();
servicos.AddSingleton<TokenServico>();
servicos.AddScoped<AutenticacaoServico>();
servicos.ConfigureOptions<ConfiguracaoJwtBearer>();
// AUTENTICAÇÃO responde "quem é você?". AUTORIZAÇÃO, "você pode fazer isso?".
// Estas linhas usam o JWT como forma de autenticação. As regras estão em ConfiguracaoJwtBearer.cs.
servicos.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
// Toda rota exige login, a menos que use AllowAnonymous.
servicos.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// Ativa os controllers, que são as classes com as rotas. O primeiro bloco define os formatos aceitos
// e enviados. AddJsonOptions define como o C# é convertido em JSON e vice-versa.
servicos.AddControllers(o =>
{
    // Só JSON. Usar [Produces] nos controllers trocaria o application/problem+json dos erros de validação.
    o.OutputFormatters.RemoveType<StringOutputFormatter>();
    foreach (var json in o.OutputFormatters.OfType<SystemTextJsonOutputFormatter>())
        json.SupportedMediaTypes.Remove("text/json");
    foreach (var json in o.InputFormatters.OfType<SystemTextJsonInputFormatter>())
    {
        json.SupportedMediaTypes.Clear();
        json.SupportedMediaTypes.Add("application/json");
    }
}).AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    // Números só como números: 1 é aceito, "1" não.
    o.JsonSerializerOptions.NumberHandling = JsonNumberHandling.Strict;
    // Evita expor nomes internos de classes nas mensagens de JSON inválido.
    o.AllowInputFormatterExceptionMessages = false;
});
// O gerador do OpenAPI lê estas opções, e não as dos controllers.
servicos.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

// Problem Details é o formato padrão de erros em APIs HTTP (RFC 9457).
// O TratadorDeErros transforma as exceções em respostas nesse formato.
servicos.AddProblemDetails(o => o.CustomizeProblemDetails = TratadorDeErros.Personalizar);
servicos.AddExceptionHandler<TratadorDeErros>();
servicos.AddHealthChecks().AddDbContextCheck<AppDbContext>("banco");
// OpenAPI é um documento JSON que descreve a API. O Swagger UI o transforma em uma página para testes.
servicos.AddOpenApi(o =>
{
    o.AddDocumentTransformer<SegurancaOpenApi>();
    o.AddOperationTransformer<SegurancaOpenApi>();
});

// Fim da parte 1. Depois de Build(), não dá mais para registrar serviços. A parte 2 começa aqui.
//
// MIDDLEWARES são etapas do pipeline. A requisição passa por eles na ordem abaixo, e a resposta volta
// na ordem inversa. Cada um pode chamar o próximo ou responder na hora. Por isso, A ORDEM IMPORTA:
// o tratamento de erros fica no começo para capturar as exceções das etapas seguintes.
var app = builder.Build();

app.UseHttpLogging();
app.UseExceptionHandler();
// Dá um corpo em Problem Details às respostas de erro que viriam vazias, como as 401 e 403.
app.UseStatusCodePages();
// Entrega os arquivos da pasta wwwroot, como o swagger-auth.js.
app.UseStaticFiles();
app.UseSwaggerUI(o =>
{
    o.DocumentTitle = "API de Chamados";
    o.SwaggerEndpoint("/openapi/v1.json", "v1");
    o.InjectJavascript("/swagger-auth.js");
    o.UseRequestInterceptor("(req) => window.chamadosAuth.antes(req)");
    o.UseResponseInterceptor("(res) => window.chamadosAuth.depois(res)");
});
// Primeiro a API descobre quem é o usuário e só depois verifica o que ele pode fazer.
// Se a ordem fosse invertida, a autorização ainda não saberia quem é o usuário.
app.UseAuthentication();
app.UseAuthorization();

// /health não consulta o banco: as checagens frequentes do Render impediriam o Neon de suspender.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false })
    .AllowAnonymous().WithHttpLogging(HttpLoggingFields.None);
app.MapHealthChecks("/health/ready")
    .AllowAnonymous().WithHttpLogging(HttpLoggingFields.None);

// Os métodos "Map..." criam ENDPOINTS, que são os destinos finais das requisições.
// MapGet cria uma rota sem controller, no estilo chamado de Minimal API.
app.MapOpenApi().AllowAnonymous();
app.MapGet("/", () => Results.Redirect("/swagger")).AllowAnonymous().ExcludeFromDescription();
// Cria os endpoints a partir dos atributos dos controllers, como [Route] e [HttpGet].
app.MapControllers();

// "await" espera a operação terminar sem prender a thread, que pode atender outras requisições.
// A API só começa a receber requisições na linha seguinte, com o banco já preparado.
// RunAsync mantém a API rodando até que alguém a encerre.
await app.InicializarBancoAsync();
await app.RunAsync();

// O compilador já cria a classe Program. Esta declaração "partial" se junta a ela e a torna pública
// de forma explícita. Os testes de integração a usam em WebApplicationFactory<Program>.
public partial class Program;
