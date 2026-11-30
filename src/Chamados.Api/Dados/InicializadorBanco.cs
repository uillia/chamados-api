using Chamados.Api.Dominio;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Chamados.Api.Dados;

/// <summary>Aplica as migrations pendentes e cria o primeiro gestor, se ainda não houver um.</summary>
public static class InicializadorBanco
{
    // MÉTODO DE EXTENSÃO: o "this" no primeiro parâmetro permite escrever app.InicializarBancoAsync(),
    // como se o método fizesse parte da classe WebApplication.
    // "async Task" indica um método assíncrono que não retorna um valor. Por convenção, o nome termina
    // em "Async".
    public static async Task InicializarBancoAsync(this WebApplication app)
    {
        // O DbContext é Scoped, mas ainda não há uma requisição. Por isso, criamos um escopo manualmente.
        // "await using" descarta o escopo e o DbContext no fim do método, mesmo se ocorrer um erro.
        await using var escopo = app.Services.CreateAsyncScope();
        var db = escopo.ServiceProvider.GetRequiredService<AppDbContext>();

        // Lê a configuração como bool e usa true se ela não existir. MigrateAsync executa só as migrations que
        // faltam. Para saber quais são, consulta a tabela __EFMigrationsHistory.
        if (app.Configuration.GetValue("Banco:AplicarMigrations", true))
            await db.Database.MigrateAsync();

        // AnyAsync só verifica se existe algum registro (EXISTS no SQL), sem carregar os dados.
        if (await db.Usuarios.AnyAsync(u => u.Perfil == Perfil.Gestor))
            return;

        var email = app.Configuration["Gestor:Email"];
        var senha = app.Configuration["Gestor:Senha"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(senha))
        {
            app.Logger.LogWarning("Não há gestor cadastrado. Defina Gestor__Email e Gestor__Senha e reinicie a API.");
            return;
        }

        email = Usuario.NormalizarEmail(email);
        if (await db.Usuarios.AnyAsync(u => u.Email == email))
        {
            // Não promove: o cadastro é público e a conta pode não ser de quem configurou a API.
            app.Logger.LogError("O e-mail de Gestor__Email já pertence a outro perfil. Use um e-mail diferente.");
            return;
        }

        var hasher = escopo.ServiceProvider.GetRequiredService<IPasswordHasher<Usuario>>();
        var gestor = new Usuario
        {
            Nome = app.Configuration["Gestor:Nome"] is { Length: > 0 } nome ? nome : "Gestor",
            Email = email,
            Perfil = Perfil.Gestor,
        };
        gestor.SenhaHash = hasher.HashPassword(gestor, senha);
        // Add só marca o objeto para inclusão. O INSERT acontece em SaveChangesAsync, que também preenche
        // gestor.Id com o valor gerado pelo banco.
        db.Usuarios.Add(gestor);
        await db.SaveChangesAsync();
        app.Logger.LogInformation("Primeiro gestor criado com id {UsuarioId}", gestor.Id);
    }
}
