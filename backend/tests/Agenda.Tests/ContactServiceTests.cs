using Agenda.Api.Domain;
using Microsoft.EntityFrameworkCore;
using static Agenda.Tests.TestDb;

namespace Agenda.Tests;

public class ContactServiceTests : IDisposable
{
    private readonly TestDb t = new();
    public void Dispose() => t.Dispose();

    // ---------- Telefone único sem depender de formatação ----------

    [Fact]
    public async Task Create_stores_only_digits()
    {
        var c = await t.Contacts.CreateAsync(Input(telefone: "+55 (11) 91234-5678"));
        Assert.Equal("11912345678", c.Telefone);
    }

    [Fact]
    public async Task Create_blocks_duplicate_phone_even_with_different_formatting()
    {
        await t.Contacts.CreateAsync(Input(telefone: "(11) 91234-5678"));

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            t.Contacts.CreateAsync(Input(nome: "Outra", email: "outra@example.com", telefone: "+55 11 91234 5678")));

        Assert.Equal(409, ex.Status);
        Assert.Equal("PHONE_DUPLICATE", ex.Code);
    }

    [Fact]
    public async Task Create_with_invalid_data_returns_validation_error()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            t.Contacts.CreateAsync(new("", "nao-e-email", "123")));

        Assert.Equal(400, ex.Status);
        Assert.Equal("VALIDATION", ex.Code);
    }

    [Fact]
    public async Task Update_to_phone_of_another_contact_conflicts()
    {
        await t.Contacts.CreateAsync(Input(telefone: "(11) 91234-5678"));
        var other = await t.Contacts.CreateAsync(Input("Bia", "bia@example.com", "(21) 98888-7777"));

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            t.Contacts.UpdateAsync(other.Id, Input("Bia", "bia@example.com", "11 91234-5678")));

        Assert.Equal("PHONE_DUPLICATE", ex.Code);
    }

    [Fact]
    public async Task Update_keeping_own_phone_is_allowed()
    {
        var c = await t.Contacts.CreateAsync(Input(telefone: "(11) 91234-5678"));

        var updated = await t.Contacts.UpdateAsync(c.Id, Input("Ana Maria", "ana@example.com", "11912345678"));

        Assert.Equal("Ana Maria", updated.Nome);
    }

    // ---------- Soft delete + restauração por 30 dias ----------

    [Fact]
    public async Task Soft_delete_moves_contact_from_active_list_to_trash()
    {
        var c = await t.Contacts.CreateAsync(Input());

        await t.Contacts.DeleteAsync(c.Id);

        Assert.Empty(await t.Contacts.ListAsync(null, trash: false));
        var trash = await t.Contacts.ListAsync(null, trash: true);
        Assert.Single(trash);
        Assert.NotNull(trash[0].RestorableUntil);
    }

    [Fact]
    public async Task Restore_within_30_days_brings_contact_back()
    {
        var c = await t.Contacts.CreateAsync(Input());
        await t.Contacts.DeleteAsync(c.Id);

        t.Time.Advance(TimeSpan.FromDays(29));
        var restored = await t.Contacts.RestoreAsync(c.Id);

        Assert.Equal("active", restored.Status);
        Assert.Single(await t.Contacts.ListAsync(null, trash: false));
    }

    [Fact]
    public async Task Restore_exactly_at_30_days_is_still_allowed()
    {
        var c = await t.Contacts.CreateAsync(Input());
        await t.Contacts.DeleteAsync(c.Id);

        t.Time.Advance(TimeSpan.FromDays(30));

        Assert.Equal("active", (await t.Contacts.RestoreAsync(c.Id)).Status);
    }

    [Fact]
    public async Task Restore_after_30_days_is_blocked()
    {
        var c = await t.Contacts.CreateAsync(Input());
        await t.Contacts.DeleteAsync(c.Id);

        t.Time.Advance(TimeSpan.FromDays(31));
        var ex = await Assert.ThrowsAsync<DomainException>(() => t.Contacts.RestoreAsync(c.Id));

        Assert.Equal(410, ex.Status);
        Assert.Equal("RESTORE_WINDOW_EXPIRED", ex.Code);
    }

    [Fact]
    public async Task Get_of_expired_trashed_contact_anonymizes_and_returns_not_found()
    {
        var c = await t.Contacts.CreateAsync(Input());
        await t.Contacts.DeleteAsync(c.Id);
        t.Time.Advance(TimeSpan.FromDays(31));

        var ex = await Assert.ThrowsAsync<DomainException>(() => t.Contacts.GetAsync(c.Id));

        Assert.Equal(404, ex.Status);
        var stored = await t.Db.Contacts.AsNoTracking().SingleAsync(x => x.Id == c.Id);
        Assert.Equal(ContactStatus.Anonymized, stored.Status);
        Assert.Null(stored.Nome);
        Assert.Null(stored.Email);
        Assert.Null(stored.Telefone);
    }

    [Fact]
    public async Task Restore_of_active_contact_conflicts()
    {
        var c = await t.Contacts.CreateAsync(Input());

        var ex = await Assert.ThrowsAsync<DomainException>(() => t.Contacts.RestoreAsync(c.Id));

        Assert.Equal("NOT_DELETED", ex.Code);
    }

    [Fact]
    public async Task Trashed_contact_cannot_be_edited()
    {
        var c = await t.Contacts.CreateAsync(Input());
        await t.Contacts.DeleteAsync(c.Id);

        var ex = await Assert.ThrowsAsync<DomainException>(() => t.Contacts.UpdateAsync(c.Id, Input("Novo")));

        Assert.Equal("CONTACT_TRASHED", ex.Code);
    }

    // ---------- Telefone de contato excluído: reservado por 30 dias, liberado depois ----------

    [Fact]
    public async Task Phone_of_trashed_contact_is_reserved_during_the_window()
    {
        var c = await t.Contacts.CreateAsync(Input(telefone: "(11) 91234-5678"));
        await t.Contacts.DeleteAsync(c.Id);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            t.Contacts.CreateAsync(Input("Outra", "outra@example.com", "11 91234-5678")));

        Assert.Equal("PHONE_DUPLICATE", ex.Code);
        Assert.Contains("lixeira", ex.Message);
    }

    [Fact]
    public async Task Phone_is_released_after_the_window_and_old_contact_is_anonymized()
    {
        var old = await t.Contacts.CreateAsync(Input(telefone: "(11) 91234-5678"));
        await t.Contacts.DeleteAsync(old.Id);
        t.Time.Advance(TimeSpan.FromDays(31));

        var fresh = await t.Contacts.CreateAsync(Input("Nova pessoa", "nova@example.com", "11912345678"));

        Assert.Equal("11912345678", fresh.Telefone);
        t.Db.ChangeTracker.Clear();
        var stored = await t.Db.Contacts.FindAsync(old.Id);
        Assert.Equal(ContactStatus.Anonymized, stored!.Status);
        Assert.Null(stored.Telefone);
    }

    [Fact]
    public async Task Purge_anonymizes_only_expired_contacts()
    {
        var expired = await t.Contacts.CreateAsync(Input("Velha", "velha@example.com", "(11) 91111-1111"));
        await t.Contacts.DeleteAsync(expired.Id);
        t.Time.Advance(TimeSpan.FromDays(20));
        var recent = await t.Contacts.CreateAsync(Input("Recente", "recente@example.com", "(11) 92222-2222"));
        await t.Contacts.DeleteAsync(recent.Id);
        t.Time.Advance(TimeSpan.FromDays(11)); // expired: 31 dias | recent: 11 dias

        var purged = await t.Contacts.PurgeExpiredAsync();

        Assert.Equal(1, purged);
        Assert.Equal("trashed", (await t.Contacts.GetAsync(recent.Id)).Status);
    }

    // ---------- Exclusão definitiva (LGPD) ----------

    [Fact]
    public async Task Anonymize_wipes_personal_data_from_the_database()
    {
        var c = await t.Contacts.CreateAsync(Input());

        await t.Contacts.AnonymizeAsync(c.Id);

        // Consulta SQL crua (sem passar pelo EF): garante que nada ficou gravado na tabela.
        using var cmd = t.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Contacts WHERE Nome IS NOT NULL OR Email IS NOT NULL OR Telefone IS NOT NULL";
        Assert.Equal(0L, (long)cmd.ExecuteScalar()!);

        cmd.CommandText = "SELECT COUNT(*) FROM Contacts WHERE AnonymizedAt IS NOT NULL";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!); // o tombstone (prova do atendimento) permanece
    }

    [Fact]
    public async Task Anonymized_contact_cannot_be_restored_even_inside_30_days()
    {
        var c = await t.Contacts.CreateAsync(Input());
        await t.Contacts.DeleteAsync(c.Id);
        await t.Contacts.AnonymizeAsync(c.Id);

        var ex = await Assert.ThrowsAsync<DomainException>(() => t.Contacts.RestoreAsync(c.Id));

        Assert.Equal(410, ex.Status);
        Assert.Equal("ANONYMIZED", ex.Code);
    }

    [Fact]
    public async Task Anonymized_contact_disappears_from_lists_and_lookups()
    {
        var c = await t.Contacts.CreateAsync(Input());
        await t.Contacts.AnonymizeAsync(c.Id);

        Assert.Empty(await t.Contacts.ListAsync(null, trash: false));
        Assert.Empty(await t.Contacts.ListAsync(null, trash: true));
        var ex = await Assert.ThrowsAsync<DomainException>(() => t.Contacts.GetAsync(c.Id));
        Assert.Equal(404, ex.Status);
    }

    [Fact]
    public async Task Anonymize_is_idempotent_and_frees_the_phone()
    {
        var c = await t.Contacts.CreateAsync(Input(telefone: "(11) 91234-5678"));

        await t.Contacts.AnonymizeAsync(c.Id);
        await t.Contacts.AnonymizeAsync(c.Id); // segunda vez não falha

        var again = await t.Contacts.CreateAsync(Input("Outra", "outra@example.com", "11912345678"));
        Assert.Equal("11912345678", again.Telefone);
    }

    [Fact]
    public async Task Anonymize_unknown_contact_returns_404()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() => t.Contacts.AnonymizeAsync(Guid.NewGuid()));
        Assert.Equal(404, ex.Status);
    }
}
