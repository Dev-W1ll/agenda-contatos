using Agenda.Api.Domain;
using static Agenda.Tests.TestDb;

namespace Agenda.Tests;

public class CsvImportTests : IDisposable
{
    private readonly TestDb t = new();
    public void Dispose() => t.Dispose();

    [Fact]
    public async Task Imports_valid_rows_and_reports_each_rejected_line_with_reason()
    {
        var csv =
            "nome,email,telefone\n" +
            "Ana,ana@example.com,(11) 91234-5678\n" +        // 2 ok
            ",sem-nome@example.com,(11) 90000-0001\n" +       // 3 nome ausente
            "Bia,bia-invalido,(11) 90000-0002\n" +            // 4 e-mail inválido
            "Caio,caio@example.com,12345\n" +                 // 5 telefone inválido
            "Dani,dani@example.com,+55 11 91234-5678\n" +     // 6 duplicado de Ana (outro formato)
            "Edu,edu@example.com,(21) 98888-7777\n" +         // 7 ok
            "Edu2,edu2@example.com,21 98888 7777\n";          // 8 duplicado de Edu

        var report = await t.Csv.ImportAsync(Csv_(csv));

        Assert.Equal(7, report.TotalRows);
        Assert.Equal(2, report.Imported);
        Assert.Equal(5, report.Rejected);
        Assert.Equal(new[] { 3, 4, 5, 6, 8 }, report.Rejections.Select(r => r.Line).ToArray());
        Assert.Equal("NOME_AUSENTE", report.Rejections.Single(r => r.Line == 3).Code);
        Assert.Equal("EMAIL_INVALIDO", report.Rejections.Single(r => r.Line == 4).Code);
        Assert.Equal("TELEFONE_INVALIDO", report.Rejections.Single(r => r.Line == 5).Code);
        Assert.Equal("12345", report.Rejections.Single(r => r.Line == 5).Phone);
        Assert.Equal("TELEFONE_DUPLICADO_NO_ARQUIVO", report.Rejections.Single(r => r.Line == 6).Code);
        Assert.Equal("+55 11 91234-5678", report.Rejections.Single(r => r.Line == 6).Phone);
        Assert.Contains("linha 2", report.Rejections.Single(r => r.Line == 6).Reason);
        Assert.Equal("TELEFONE_DUPLICADO_NO_ARQUIVO", report.Rejections.Single(r => r.Line == 8).Code);

        // só as 2 linhas válidas foram persistidas
        Assert.Equal(2, (await t.Contacts.ListAsync(null, trash: false)).Count);
    }

    [Fact]
    public async Task Rejects_phone_that_already_exists_in_the_database()
    {
        await t.Contacts.CreateAsync(Input(telefone: "(11) 91234-5678"));

        var report = await t.Csv.ImportAsync(Csv_("nome,email,telefone\nOutra,outra@example.com,+55 11 91234 5678\n"));

        Assert.Equal(0, report.Imported);
        var r = Assert.Single(report.Rejections);
        Assert.Equal(2, r.Line);
        Assert.Equal("TELEFONE_DUPLICADO", r.Code);
    }

    [Fact]
    public async Task Rejects_phone_that_belongs_to_a_trashed_contact()
    {
        var c = await t.Contacts.CreateAsync(Input(telefone: "(11) 91234-5678"));
        await t.Contacts.DeleteAsync(c.Id);

        var report = await t.Csv.ImportAsync(Csv_("nome,email,telefone\nOutra,outra@example.com,11912345678\n"));

        var r = Assert.Single(report.Rejections);
        Assert.Equal("TELEFONE_DUPLICADO", r.Code);
        Assert.Contains("lixeira", r.Reason);
    }

    [Fact]
    public async Task Accepts_semicolon_delimiter_any_column_order_and_quoted_fields()
    {
        var csv = "telefone;nome;email\r\n\"11 91234-5678\";\"Silva, Ana\";ana@example.com\r\n";

        var report = await t.Csv.ImportAsync(Csv_(csv));

        Assert.Equal(1, report.Imported);
        var saved = Assert.Single(await t.Contacts.ListAsync(null, trash: false));
        Assert.Equal("Silva, Ana", saved.Nome);
        Assert.Equal("11912345678", saved.Telefone);
    }

    [Fact]
    public async Task Ignores_utf8_bom_and_blank_lines()
    {
        var csv = "nome,email,telefone\n\nAna,ana@example.com,11912345678\n\n";

        var report = await t.Csv.ImportAsync(Csv_(csv, withBom: true));

        Assert.Equal(1, report.TotalRows);
        Assert.Equal(1, report.Imported);
    }

    [Fact]
    public async Task Bad_row_shape_does_not_abort_the_batch()
    {
        var csv =
            "nome,email,telefone\n" +
            "Ana,ana@example.com,11912345678,coluna-extra\n" + // 2 colunas a mais
            "Bia,bia@example.com\n" +                           // 3 sem telefone
            "Caio,caio@example.com,(21) 98888-7777\n" +         // 4 ok
            "\"Dani,dani@example.com,(31) 97777-6666\n";         // 5 aspas não fechadas

        var report = await t.Csv.ImportAsync(Csv_(csv));

        Assert.Equal(1, report.Imported);
        Assert.Equal("LINHA_MALFORMADA", report.Rejections.Single(r => r.Line == 2).Code);
        Assert.Equal("TELEFONE_AUSENTE", report.Rejections.Single(r => r.Line == 3).Code);
        Assert.Equal("LINHA_MALFORMADA", report.Rejections.Single(r => r.Line == 5).Code);
    }

    [Theory]
    [InlineData("", "CSV_EMPTY")]
    [InlineData("   \n  \n", "CSV_EMPTY")]
    [InlineData("nome,email,telefone\n", "CSV_EMPTY")]             // só cabeçalho
    [InlineData("foo,bar\n1,2\n", "CSV_INVALID_HEADER")]
    public async Task Invalid_file_fails_the_whole_import_with_400(string content, string expectedCode)
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() => t.Csv.ImportAsync(Csv_(content)));

        Assert.Equal(400, ex.Status);
        Assert.Equal(expectedCode, ex.Code);
    }
}
