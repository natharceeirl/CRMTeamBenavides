namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// El importe en letras de la leyenda 1000: «CIENTO DIECIOCHO CON 00/100 SOLES».
/// </summary>
public static class MontoEnLetras
{
    private static readonly string[] Unidades =
        ["", "UNO", "DOS", "TRES", "CUATRO", "CINCO", "SEIS", "SIETE", "OCHO", "NUEVE"];

    private static readonly string[] DiezADiecinueve =
        ["DIEZ", "ONCE", "DOCE", "TRECE", "CATORCE", "QUINCE", "DIECISÉIS", "DIECISIETE", "DIECIOCHO", "DIECINUEVE"];

    private static readonly string[] Veintes =
        ["VEINTE", "VEINTIUNO", "VEINTIDÓS", "VEINTITRÉS", "VEINTICUATRO", "VEINTICINCO", "VEINTISÉIS", "VEINTISIETE", "VEINTIOCHO", "VEINTINUEVE"];

    private static readonly string[] Decenas =
        ["", "", "", "TREINTA", "CUARENTA", "CINCUENTA", "SESENTA", "SETENTA", "OCHENTA", "NOVENTA"];

    private static readonly string[] Centenas =
        ["", "CIENTO", "DOSCIENTOS", "TRESCIENTOS", "CUATROCIENTOS", "QUINIENTOS", "SEISCIENTOS", "SETECIENTOS", "OCHOCIENTOS", "NOVECIENTOS"];

    public static string Convertir(decimal monto, string moneda = "PEN")
    {
        if (monto < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(monto), "El monto no puede ser negativo.");
        }

        monto = decimal.Round(monto, 2, MidpointRounding.AwayFromZero);
        var entero = (long)decimal.Truncate(monto);
        var centimos = (int)((monto - entero) * 100);

        var letras = entero == 0 ? "CERO" : Numero(entero);
        var nombreMoneda = moneda.ToUpperInvariant() switch
        {
            "USD" => "DÓLARES AMERICANOS",
            _ => "SOLES"
        };

        return $"{letras} CON {centimos:00}/100 {nombreMoneda}";
    }

    private static string Numero(long n)
    {
        if (n >= 1_000_000_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(n), "Monto fuera de rango.");
        }

        var partes = new List<string>();

        var millones = n / 1_000_000;
        if (millones > 0)
        {
            partes.Add(millones == 1 ? "UN MILLÓN" : $"{Numero(millones, apocope: true)} MILLONES");
            n %= 1_000_000;
        }

        var miles = n / 1000;
        if (miles > 0)
        {
            partes.Add(miles == 1 ? "MIL" : $"{Tres((int)miles, apocope: true)} MIL");
            n %= 1000;
        }

        if (n > 0)
        {
            partes.Add(Tres((int)n, apocope: false));
        }

        return string.Join(' ', partes);
    }

    // Para millones de más de tres cifras (p. ej. 1.500 millones).
    private static string Numero(long n, bool apocope)
    {
        var texto = Numero(n);
        return apocope ? Apocopar(texto) : texto;
    }

    /// <summary>De 1 a 999. Con <paramref name="apocope"/>, «UNO» final pasa a «UN» (delante de MIL o MILLONES).</summary>
    private static string Tres(int n, bool apocope)
    {
        if (n == 100)
        {
            return "CIEN";
        }

        var centena = n / 100;
        var resto = n % 100;
        var partes = new List<string>();

        if (centena > 0)
        {
            partes.Add(Centenas[centena]);
        }

        if (resto > 0)
        {
            partes.Add(Dos(resto));
        }

        var texto = string.Join(' ', partes);
        return apocope ? Apocopar(texto) : texto;
    }

    private static string Dos(int n) => n switch
    {
        < 10 => Unidades[n],
        < 20 => DiezADiecinueve[n - 10],
        < 30 => Veintes[n - 20],
        _ => n % 10 == 0 ? Decenas[n / 10] : $"{Decenas[n / 10]} Y {Unidades[n % 10]}"
    };

    private static string Apocopar(string texto)
    {
        if (texto.EndsWith("VEINTIUNO", StringComparison.Ordinal))
        {
            return texto[..^"VEINTIUNO".Length] + "VEINTIÚN";
        }

        return texto.EndsWith("UNO", StringComparison.Ordinal) ? texto[..^1] : texto;
    }
}
