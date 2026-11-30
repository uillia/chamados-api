using Npgsql;

namespace Chamados.Api.Dados;

// Classe "static": só tem membros estáticos, e não dá para criar objetos dela. É útil para funções que
// não guardam estado.
public static class ConexaoPostgres
{
    /// <summary>
    /// Usa ConnectionStrings__Padrao, se definida. Caso contrário, monta a conexão com as
    /// variáveis PGHOST, PGDATABASE, PGUSER e PGPASSWORD, no formato fornecido pelo Neon.
    /// </summary>
    public static string Obter(IConfiguration configuracao)
    {
        // "is { } conexao" verifica se o valor não é nulo e o guarda na variável "conexao".
        if (configuracao.GetConnectionString("Padrao") is { } conexao && !string.IsNullOrWhiteSpace(conexao))
            return Normalizar(conexao);

        string[] obrigatorias = ["PGHOST", "PGDATABASE", "PGUSER", "PGPASSWORD"];
        // LINQ permite consultar coleções em C#. Where filtra os itens, e ToList executa a consulta e cria uma
        // lista. Este LINQ roda na memória. Com um DbSet, ele viraria SQL.
        var ausentes = obrigatorias.Where(nome => string.IsNullOrWhiteSpace(configuracao[nome])).ToList();
        if (ausentes.Count > 0)
            throw new InvalidOperationException(
                $"Banco não configurado. Defina ConnectionStrings__Padrao ou preencha: {string.Join(", ", ausentes)}.");

        return new NpgsqlConnectionStringBuilder
        {
            Host = configuracao["PGHOST"],
            Port = configuracao.GetValue("PGPORT", 5432),
            Database = configuracao["PGDATABASE"],
            Username = configuracao["PGUSER"],
            Password = configuracao["PGPASSWORD"],
            // Sem PGSSLMODE, exige TLS: estas variáveis são usadas com um banco remoto.
            SslMode = LerSslMode(configuracao["PGSSLMODE"] is { Length: > 0 } ssl ? ssl : "require"),
        }.ConnectionString;
    }

    // Converte texto em enum: "verify-full" vira "verifyfull" e depois SslMode.VerifyFull.
    private static SslMode LerSslMode(string valor) => Enum.Parse<SslMode>(valor.Replace("-", ""), ignoreCase: true);

    /// <summary>
    /// O Neon também fornece a conexão como URI (postgresql://...), formato que o Npgsql não aceita.
    /// Converte a URI; strings no formato "Host=...;Database=..." passam sem alteração.
    /// </summary>
    public static string Normalizar(string conexao)
    {
        conexao = conexao.Trim();
        if (!conexao.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !conexao.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            return conexao;

        var uri = new Uri(conexao);
        // Uma URI tem o formato postgresql://usuario:senha@host/banco. O 2 em Split limita o resultado a duas
        // partes, para não cortar a senha se ela tiver ":". UnescapeDataString decodifica caracteres
        // especiais: "%40" volta a ser "@", por exemplo.
        var credenciais = uri.UserInfo.Split(':', 2);
        var resultado = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(credenciais[0]),
            // Operador ternário: "condição ? valor se verdadeira : valor se falsa".
            Password = credenciais.Length > 1 ? Uri.UnescapeDataString(credenciais[1]) : null,
        };

        foreach (var parametro in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var partes = parametro.Split('=', 2);
            var valor = partes.Length > 1 ? Uri.UnescapeDataString(partes[1]) : "";
            switch (partes[0].ToLowerInvariant())
            {
                case "sslmode":
                    resultado.SslMode = LerSslMode(valor);
                    break;
                case "channel_binding":
                    resultado.ChannelBinding = Enum.Parse<ChannelBinding>(valor, ignoreCase: true);
                    break;
            }
        }

        return resultado.ConnectionString;
    }
}
