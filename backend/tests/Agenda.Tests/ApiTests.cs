using System.Net;
using System.Net.Http.Json;
using System.Text;
using Agenda.Api.Data;
using Agenda.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Agenda.Tests;

/// <summary>API real em memória (TestServer) com banco SQLite temporário e relógio controlável.</summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"agenda-test-{Guid.NewGuid():N}.db");
    public FakeTime Time { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AgendaDbContext>>();
            services.AddDbContext<AgendaDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { File.Delete(_dbPath); } catch { /* arquivo temporário: ignorar */ }
    }
}

/// <summary>Testes do contrato HTTP: status codes e códigos de erro que o front consome.</summary>
public class ApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record ErrorBody(string Code, string Message);

    private readonly HttpClient _http = factory.CreateClient();
    private static int _phoneSeq = 10_000_000;

    // Telefone válido e único por chamada (11 + 9 + 8 dígitos): os testes não colidem entre si.
    private static string NewPhone() => $"119{Interlocked.Increment(ref _phoneSeq):D8}";

    private async Task<ContactDto> CreateContact(string? phone = null)
    {
        var response = await _http.PostAsJsonAsync("/api/contacts",
            new ContactInput("Fulano", $"fulano{Guid.NewGuid():N}@example.com", phone ?? NewPhone()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ContactDto>())!;
    }

    [Fact]
    public async Task Duplicate_phone_with_different_formatting_returns_409_with_stable_code()
    {
        await CreateContact("(11) 98765-4321");

        var response = await _http.PostAsJsonAsync("/api/contacts",
            new ContactInput("Outro", "outro@example.com", "+55 11 98765 4321"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("PHONE_DUPLICATE", (await response.Content.ReadFromJsonAsync<ErrorBody>())!.Code);
    }

    [Fact]
    public async Task Invalid_payload_returns_400_validation()
    {
        var response = await _http.PostAsJsonAsync("/api/contacts", new ContactInput("", "x", "1"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION", (await response.Content.ReadFromJsonAsync<ErrorBody>())!.Code);
    }

    [Fact]
    public async Task Malformed_json_returns_standard_validation_error()
    {
        using var content = new StringContent("{", Encoding.UTF8, "application/json");

        var response = await _http.PostAsync("/api/contacts", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<ErrorBody>())!;
        Assert.Equal("VALIDATION", error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task Delete_then_restore_inside_window_works_and_after_window_returns_410()
    {
        var c = await CreateContact();

        Assert.Equal(HttpStatusCode.NoContent, (await _http.DeleteAsync($"/api/contacts/{c.Id}")).StatusCode);
        factory.Time.Advance(TimeSpan.FromDays(29));
        Assert.Equal(HttpStatusCode.OK, (await _http.PostAsync($"/api/contacts/{c.Id}/restore", null)).StatusCode);

        await _http.DeleteAsync($"/api/contacts/{c.Id}");
        factory.Time.Advance(TimeSpan.FromDays(31));
        var late = await _http.PostAsync($"/api/contacts/{c.Id}/restore", null);

        Assert.Equal(HttpStatusCode.Gone, late.StatusCode);
        Assert.Equal("RESTORE_WINDOW_EXPIRED", (await late.Content.ReadFromJsonAsync<ErrorBody>())!.Code);
    }

    [Fact]
    public async Task Anonymize_is_irreversible_over_http()
    {
        var c = await CreateContact();
        await _http.DeleteAsync($"/api/contacts/{c.Id}");

        Assert.Equal(HttpStatusCode.NoContent, (await _http.PostAsync($"/api/contacts/{c.Id}/anonymize", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync($"/api/contacts/{c.Id}")).StatusCode);
        var restore = await _http.PostAsync($"/api/contacts/{c.Id}/restore", null);
        Assert.Equal(HttpStatusCode.Gone, restore.StatusCode);
        Assert.Equal("ANONYMIZED", (await restore.Content.ReadFromJsonAsync<ErrorBody>())!.Code);
    }

    [Fact]
    public async Task Import_endpoint_returns_report_with_imported_and_rejected_rows()
    {
        var rejectedPhone = NewPhone();
        var csv = $"nome,email,telefone\nAna,ana{Guid.NewGuid():N}@example.com,{NewPhone()}\n,sem-nome@example.com,{rejectedPhone}\n";
        using var form = new MultipartFormDataContent { { new StringContent(csv), "file", "contatos.csv" } };

        var response = await _http.PostAsync("/api/contacts/import", form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = (await response.Content.ReadFromJsonAsync<ImportReport>())!;
        Assert.Equal(1, report.Imported);
        Assert.Equal(1, report.Rejected);
        Assert.Equal(3, report.Rejections[0].Line);
        Assert.Equal(rejectedPhone, report.Rejections[0].Phone);
        Assert.Equal("NOME_AUSENTE", report.Rejections[0].Code);
    }

    [Fact]
    public async Task Import_rejects_non_csv_file_with_400()
    {
        using var form = new MultipartFormDataContent { { new StringContent("qualquer coisa"), "file", "contatos.txt" } };

        var response = await _http.PostAsync("/api/contacts/import", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("CSV_INVALID_FILE", (await response.Content.ReadFromJsonAsync<ErrorBody>())!.Code);
    }
}
