using Chamados.Api.Dominio;
using Microsoft.EntityFrameworkCore;

namespace Chamados.Api.Dados;

// O DbContext representa uma sessão de trabalho com o banco e tem três funções principais:
//   1. Converter consultas em C# (LINQ) para SQL.
//   2. Acompanhar mudanças nos objetos carregados (change tracking).
//   3. Salvar todas elas de uma vez, em uma transação, com SaveChangesAsync.
// Ele é Scoped (um por requisição) e não aceita operações simultâneas. Por isso, não use Task.WhenAll
// com o mesmo DbContext.
//
// ": DbContext(options)" herda de DbContext e passa as opções definidas em Program.cs para ele.
//
// Esta classe só descreve as tabelas. A API não as cria nem altera: elas já precisam existir no banco.
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    // Cada DbSet representa uma tabela. Por exemplo, db.Usuarios.Where(u => u.Ativo) vira um SELECT com
    // WHERE. <Usuario> é um GENÉRICO: DbSet funciona com qualquer entidade, e aqui usamos Usuario.
    public DbSet<Usuario> Usuarios => Set<Usuario>();

    // "override" substitui um método da classe base. "protected" permite acesso só a esta classe e às que
    // herdam dela. A convenção abaixo vale para todas as propriedades do tipo Perfil.
    protected override void ConfigureConventions(ModelConfigurationBuilder configuracao)
    {
        // Grava o perfil com os nomes usados no banco (veja ConversorPerfil.cs).
        configuracao.Properties<Perfil>().HaveConversion<ConversorPerfil>().HaveMaxLength(20);
    }

    // Aqui, a FLUENT API informa os tamanhos das colunas. O que não está aqui segue as convenções do EF Core:
    // "Id" é a chave primária, e string sem "?" corresponde a uma coluna NOT NULL.
    // O banco também tem um índice único em lower(email), que impede e-mails repetidos (RF01). Só consultar
    // antes de salvar não bastaria: dois cadastros simultâneos poderiam passar por essa consulta.
    protected override void OnModelCreating(ModelBuilder modelo)
    {
        modelo.Entity<Usuario>(e =>
        {
            e.Property(u => u.Nome).HasMaxLength(150);
            e.Property(u => u.Email).HasMaxLength(254);
            e.Property(u => u.SenhaHash).HasMaxLength(255);
        });
    }
}
