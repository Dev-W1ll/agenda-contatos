using Agenda.Api.Data;
using Agenda.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Agenda.Tests;

/// <summary>Relógio controlável: permite testar "29 dias vs 31 dias" sem esperar.</summary>
public sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>
/// Banco SQLite em memória real (não o provider InMemory do EF): assim o índice único
/// e as constraints se comportam como em produção.
/// </summary>
public sealed class TestDb : IDisposable
{
    public SqliteConnection Connection { get; }
    public AgendaDbContext Db { get; }
    public FakeTime Time { get; } = new();
    public ContactService Contacts { get; }
    public CsvImportService Csv { get; }

    public TestDb()
    {
        Connection = new SqliteConnection("DataSource=:memory:");
        Connection.Open(); // a base em memória vive enquanto a conexão estiver aberta

        Db = new AgendaDbContext(new DbContextOptionsBuilder<AgendaDbContext>().UseSqlite(Connection).Options);
        Db.Database.EnsureCreated();

        Contacts = new ContactService(Db, Time, NullLogger<ContactService>.Instance);
        Csv = new CsvImportService(Db, Contacts, Time);
    }

    public static ContactInput Input(string nome = "Ana", string email = "ana@example.com", string telefone = "(11) 91234-5678") =>
        new(nome, email, telefone);

    public static MemoryStream Csv_(string content, bool withBom = false)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(content);
        var bytes = withBom ? System.Text.Encoding.UTF8.GetPreamble().Concat(body).ToArray() : body;
        return new MemoryStream(bytes);
    }

    public void Dispose()
    {
        Db.Dispose();
        Connection.Dispose();
    }
}
