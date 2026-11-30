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
// MIGRATIONS são as versões da estrutura do banco e ficam em Dados/Migrations. Como são geradas pelo
// "dotnet ef", não receberam comentários de estudo. Quando você altera as entidades ou este arquivo
// e isso muda o banco, precisa criar uma nova migration com "dotnet ef migrations add Nome".
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    // Cada DbSet representa uma tabela. Por exemplo, db.Usuarios.Where(u => u.Ativo) vira um SELECT com
    // WHERE. <Usuario> é um GENÉRICO: DbSet funciona com qualquer entidade, e aqui usamos Usuario.
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Sessao> Sessoes => Set<Sessao>();

    // "override" substitui um método da classe base. "protected" permite acesso só a esta classe e às que
    // herdam dela. A convenção abaixo vale para todas as propriedades do tipo Perfil.
    protected override void ConfigureConventions(ModelConfigurationBuilder configuracao)
    {
        // Enums gravados como texto: o banco fica legível e a ordem no código pode mudar.
        configuracao.Properties<Perfil>().HaveConversion<string>().HaveMaxLength(20);
    }

    // Aqui, a FLUENT API define tabelas, tamanhos, índices e relacionamentos. O que não está aqui segue as
    // convenções do EF Core: "Id" é a chave primária, e string sem "?" vira uma coluna NOT NULL.
    protected override void OnModelCreating(ModelBuilder modelo)
    {
        modelo.Entity<Usuario>(e =>
        {
            e.Property(u => u.Nome).HasMaxLength(120);
            e.Property(u => u.Email).HasMaxLength(200);
            e.Property(u => u.SenhaHash).HasMaxLength(500);
            // ÍNDICE ÚNICO: acelera a busca por e-mail, e o banco impede repetições (RF01). Só consultar antes de
            // salvar não bastaria: dois cadastros simultâneos poderiam passar por essa consulta.
            e.HasIndex(u => u.Email).IsUnique();
        });

        modelo.Entity<Sessao>(e =>
        {
            // O id vem do C# (veja Sessao.cs), e não do banco.
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.TokenHash).HasMaxLength(64);
            e.HasIndex(s => s.TokenHash).IsUnique();
            // Uma sessão tem um usuário (HasOne), e um usuário pode ter várias sessões (WithMany).
            // Com Cascade, apagar o usuário também apaga as sessões dele.
            e.HasOne(s => s.Usuario).WithMany().HasForeignKey(s => s.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
