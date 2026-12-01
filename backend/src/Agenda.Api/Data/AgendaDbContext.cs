using Agenda.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agenda.Api.Data;

public class AgendaDbContext(DbContextOptions<AgendaDbContext> options) : DbContext(options)
{
    public DbSet<Contact> Contacts => Set<Contact>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Contact>(e =>
        {
            e.HasKey(c => c.Id);
            e.Property(c => c.Nome).HasMaxLength(ContactRules.MaxNameLength);
            e.Property(c => c.Email).HasMaxLength(254);
            e.Property(c => c.Telefone).HasMaxLength(11);

            // A garantia final de "telefone único" é do BANCO (a checagem no serviço só dá a mensagem amigável).
            // Cobre ativos E contatos na lixeira (telefone reservado durante os 30 dias).
            // NULL não conflita: contatos anonimizados liberam o telefone.
            e.HasIndex(c => c.Telefone).IsUnique();

            e.HasIndex(c => c.DeletedAt); // usado pela lixeira e pela purga
        });
    }
}
