namespace CRMTeamBenavides.Api.Services;

/// <summary>
/// Validación, normalización y ordenamiento natural para el número visible de una Orden de Servicio.
/// Soporta números libres puramente numéricos ("15", "00105"), con prefijo ("OS-000001", "OT-2026-10")
/// o alfanuméricos ("A-2", "A-10"), manteniendo compatibilidad con órdenes históricas.
/// </summary>
public static class NumeroOrdenHelper
{
    public const int LongitudMaxima = 50;

    /// <summary>
    /// Normaliza un número de orden ingresado manualmente.
    /// Si <paramref name="numeroOrden"/> es null, devuelve (null, null) para que quien llama decida
    /// si mantiene el valor actual o usa un respaldo.
    /// </summary>
    public static (string? Valor, string? Error) NormalizarYValidar(string? numeroOrden)
    {
        if (numeroOrden is null)
        {
            return (null, null);
        }

        var limpio = numeroOrden.Trim();
        if (limpio.Length == 0)
        {
            return (null, "El número de orden no puede estar vacío.");
        }

        if (limpio.Length > LongitudMaxima)
        {
            return (null, $"El número de orden no puede superar los {LongitudMaxima} caracteres.");
        }

        return (limpio, null);
    }

    /// <summary>
    /// Compara dos números de orden en orden natural (numérico en segmentos de dígitos,
    /// insensible a mayúsculas en segmentos de texto). Los valores vacíos o nulos quedan al final.
    /// </summary>
    public static int CompararNatural(string? a, string? b)
    {
        var sa = a?.Trim() ?? string.Empty;
        var sb = b?.Trim() ?? string.Empty;

        if (sa.Length == 0 && sb.Length == 0) return 0;
        if (sa.Length == 0) return 1;
        if (sb.Length == 0) return -1;

        var ia = 0;
        var ib = 0;

        while (ia < sa.Length && ib < sb.Length)
        {
            var aEsDigito = char.IsAsciiDigit(sa[ia]);
            var bEsDigito = char.IsAsciiDigit(sb[ib]);

            if (aEsDigito && bEsDigito)
            {
                var finA = ia;
                while (finA < sa.Length && char.IsAsciiDigit(sa[finA])) finA++;
                var finB = ib;
                while (finB < sb.Length && char.IsAsciiDigit(sb[finB])) finB++;

                var segA = sa.AsSpan(ia, finA - ia).TrimStart('0');
                var segB = sb.AsSpan(ib, finB - ib).TrimStart('0');

                var cmpLen = segA.Length.CompareTo(segB.Length);
                if (cmpLen != 0) return cmpLen;

                var cmpNum = segA.CompareTo(segB, StringComparison.Ordinal);
                if (cmpNum != 0) return cmpNum;

                ia = finA;
                ib = finB;
            }
            else if (!aEsDigito && !bEsDigito)
            {
                var finA = ia;
                while (finA < sa.Length && !char.IsAsciiDigit(sa[finA])) finA++;
                var finB = ib;
                while (finB < sb.Length && !char.IsAsciiDigit(sb[finB])) finB++;

                var cmpTxt = sa.AsSpan(ia, finA - ia).CompareTo(sb.AsSpan(ib, finB - ib), StringComparison.OrdinalIgnoreCase);
                if (cmpTxt != 0) return cmpTxt;

                ia = finA;
                ib = finB;
            }
            else
            {
                return aEsDigito ? -1 : 1;
            }
        }

        if (ia < sa.Length) return 1;
        if (ib < sb.Length) return -1;

        var cmpInsensitive = StringComparer.OrdinalIgnoreCase.Compare(sa, sb);
        if (cmpInsensitive != 0) return cmpInsensitive;

        return StringComparer.Ordinal.Compare(sa, sb);
    }

    /// <summary>
    /// Ordena una colección por número de orden en sentido ascendente o descendente.
    /// Los elementos sin número siempre se colocan al final, ordenados por la fecha de desempate descendente.
    /// </summary>
    public static List<T> OrdenarPorNumero<T>(
        IEnumerable<T> elementos,
        Func<T, string?> selectorNumero,
        Func<T, DateTime> selectorDesempate,
        bool descendente)
    {
        var lista = elementos.ToList();
        lista.Sort((x, y) =>
        {
            var nx = selectorNumero(x)?.Trim();
            var ny = selectorNumero(y)?.Trim();
            var xVacio = string.IsNullOrEmpty(nx);
            var yVacio = string.IsNullOrEmpty(ny);

            if (xVacio && yVacio)
            {
                return selectorDesempate(y).CompareTo(selectorDesempate(x));
            }
            if (xVacio) return 1;
            if (yVacio) return -1;

            var cmp = CompararNatural(nx, ny);
            if (cmp != 0) return descendente ? -cmp : cmp;

            return selectorDesempate(y).CompareTo(selectorDesempate(x));
        });
        return lista;
    }
}
