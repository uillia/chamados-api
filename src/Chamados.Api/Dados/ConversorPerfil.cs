using Chamados.Api.Dominio;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Chamados.Api.Dados;

// CONVERSOR DE VALOR: o EF Core o usa ao gravar, ao ler e ao montar os filtros das consultas. Assim, o
// resto da API usa só o enum Perfil, sem precisar saber os nomes usados no banco.
/// <summary>Converte o perfil nos valores aceitos pelo banco: SOLICITANTE, TECNICO e ADMIN (o gestor).</summary>
public class ConversorPerfil() : ValueConverter<Perfil, string>(perfil => ParaBanco(perfil), texto => DoBanco(texto))
{
    // Não há um valor padrão de propósito: um perfil desconhecido causa um erro, em vez de virar outro perfil.
    private static string ParaBanco(Perfil perfil) => perfil switch
    {
        Perfil.Solicitante => "SOLICITANTE",
        Perfil.Tecnico => "TECNICO",
        Perfil.Gestor => "ADMIN",
        _ => throw new InvalidOperationException($"Perfil sem valor correspondente no banco: {perfil}."),
    };

    private static Perfil DoBanco(string texto) => texto switch
    {
        "SOLICITANTE" => Perfil.Solicitante,
        "TECNICO" => Perfil.Tecnico,
        "ADMIN" => Perfil.Gestor,
        _ => throw new InvalidOperationException($"Perfil desconhecido no banco: {texto}."),
    };
}
