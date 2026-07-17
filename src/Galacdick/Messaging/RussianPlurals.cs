namespace Galacdick.Messaging;

/// <summary>Выбор формы склонения по количеству (правила русских числительных).</summary>
public static class RussianPlurals
{
    /// <summary>Для целых: 1/21/101 → one, 2–4/22–24 → few (кроме 11–14 → many), иначе many.</summary>
    public static string Select(long count, PluralForms forms)
    {
        var abs = Math.Abs(count);
        var mod100 = abs % 100;
        if (mod100 is >= 11 and <= 14) return forms.Many;
        return (abs % 10) switch
        {
            1 => forms.One,
            >= 2 and <= 4 => forms.Few,
            _ => forms.Many,
        };
    }

    /// <summary>Дробное количество — родительный ед. («1,5 башни»); целое — по правилам целых.</summary>
    public static string Select(double count, PluralForms forms) =>
        count == Math.Floor(count)
            ? Select((long)count, forms)
            : forms.Fractional ?? forms.Few;
}
