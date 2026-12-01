namespace Agenda.Api.Domain;

/// <summary>
/// Premissa: telefones brasileiros. Guardamos SOMENTE dígitos, com DDD e sem DDI.
///   "+55 (11) 91234-5678" -> "11912345678"   (celular: 11 dígitos, começa com 9 após o DDD)
///   "(11) 3123-4567"      -> "1131234567"    (fixo: 10 dígitos)
/// Números internacionais são rejeitados (ponto a validar com o produto).
/// </summary>
public static class PhoneNormalizer
{
    public static string Digits(string? raw) =>
        new((raw ?? "").Where(char.IsAsciiDigit).ToArray());

    /// <summary>Retorna true se o telefone é válido; normalized sempre traz os dígitos resultantes.</summary>
    public static bool TryNormalize(string? raw, out string normalized)
    {
        var d = Digits(raw);

        // DDI 55 só é removido quando o tamanho confirma que ele está presente (12 ou 13 dígitos).
        // Assim um número 11 dígitos com DDD 55 (RS) não é confundido com DDI.
        if ((d.Length is 12 or 13) && d.StartsWith("55", StringComparison.Ordinal))
            d = d[2..];

        normalized = d;

        if (d.Length is not (10 or 11)) return false;
        if (d[0] == '0' || d[1] == '0') return false;      // DDD 11..99
        if (d.Length == 11 && d[2] != '9') return false;   // celular começa com 9
        return true;
    }
}
