using Agenda.Api.Domain;

namespace Agenda.Tests;

public class PhoneNormalizerTests
{
    [Theory]
    [InlineData("(11) 91234-5678", "11912345678")]
    [InlineData("11 91234 5678", "11912345678")]
    [InlineData("+55 (11) 91234-5678", "11912345678")]
    [InlineData("5511912345678", "11912345678")]
    [InlineData("(11) 3123-4567", "1131234567")]
    [InlineData("+55 11 3123-4567", "1131234567")]
    [InlineData("(55) 99123-4567", "55991234567")] // DDD 55 (RS) não pode ser confundido com o DDI 55
    public void Different_formats_normalize_to_the_same_digits(string raw, string expected)
    {
        Assert.True(PhoneNormalizer.TryNormalize(raw, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("12345")]
    [InlineData("(11) 81234-5678")]   // 11 dígitos, mas celular precisa começar com 9
    [InlineData("(01) 91234-5678")]   // DDD inválido
    [InlineData("+1 415 555 2671")]   // internacional: fora do escopo
    public void Invalid_phones_are_rejected(string raw)
    {
        Assert.False(PhoneNormalizer.TryNormalize(raw, out _));
    }
}
