using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Castar.LocalAi;

internal static class ClassificationText
{
    private const RegexOptions ReceiptTextOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex CardPaymentWithoutDetails = new(
        @"^(?:покупка|оплата|операция)\s+по\s+карте(?:\s*[№#:]?\s*[0-9][0-9\s*-]*)?$", ReceiptTextOptions);
    private static readonly Regex MealWithoutContext = new(
        @"^(?:кофе|чай|эспрессо|супы?|пицц[аы]|бургеры?|салаты?|пироги?|коктейл[ьи]|борщ|рассольник|лагман|хинкали|удон|kafa|čaj|caj|espresso|supa|pizza|pica|burger|koktel)[.!?]?$",
        ReceiptTextOptions);
    private static readonly Regex IncomeWithoutDetails = new(
        @"^(?:мама|папа|родители|бабушка|дедушка|т[её]тя|дядя|бонусы?)[.!]?$", ReceiptTextOptions);

    private static readonly Regex PackagingDetails = new(
        @"\b(?:упаков\p{L}*|фасован\p{L}*|заморож\p{L}*|запечатан\p{L}*|разлив\p{L}*|pakov\p{L}*|zamrzn\p{L}*|packag\p{L}*|frozen)\b",
        ReceiptTextOptions);

    internal static bool CanUsePurchaseTitle(string name) => !name.Any(char.IsDigit) && !PackagingDetails.IsMatch(name)
        && NormalizeAlias(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(word => word.Length > 2) <= 4;

    private static readonly Regex VenueKindInTitle = new(
        @"\b(?:кафе|ресторан|кофейн[яе]|пиццери[яи]|чайная|паб|бар|čajdžinica)\b", ReceiptTextOptions);
    private static readonly Regex ShopKindInTitle = new(
        @"\b(?:супермаркет|гипермаркет|универсам|магазин|supermarket)\b", ReceiptTextOptions);
    private static readonly Regex ShopSectionInTitle = new(
        @"\b(?:отдел\p{L}*|полк\p{L}*|секци\p{L}*|pakovan\p{L}*|заморож\p{L}*|фасован\p{L}*)\b", ReceiptTextOptions);
    private static readonly Regex GroupNoteInTitle = new(
        @"^(?:посиделки|заметка|примечание|покупки|заказ|разобрать|список)\b", ReceiptTextOptions);

    private static bool HasExplicitPurchaseContext(string title)
    {
        if (GroupNoteInTitle.IsMatch(title))
        {
            return false;
        }

        var venue = VenueKindInTitle.IsMatch(title);
        var shop = ShopKindInTitle.IsMatch(title);
        return venue && !shop || !venue && shop && ShopSectionInTitle.IsMatch(title);
    }

    internal static string? PreparePurchaseTitle(string? title, IReadOnlyList<LocalAiItem> items)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var trimmed = title.Trim();
        if (trimmed.Length > 120 || trimmed.Any(char.IsControl) || !HasExplicitPurchaseContext(trimmed))
        {
            return null;
        }

        var lookup = NormalizeAlias(trimmed);
        if (lookup is "покупка" or "покупки" or "расход" or "расходы" or "чек" or "товары"
            || items.Any(item => NormalizeAlias(item.Name) == lookup))
        {
            return null;
        }

        return trimmed;
    }

    private static readonly Regex GroupLabelWithoutContext = new(
        @"\b(?:покупки|понедельник|вторник|среда|четверг|пятница|суббота|воскресенье)\b", ReceiptTextOptions);

    private static bool MayDescribePurchase(string? title, string name)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        var trimmed = title.Trim();
        if (trimmed.Length > 120 || trimmed.Any(char.IsControl) || !trimmed.Any(char.IsLetter)
            || GroupNoteInTitle.IsMatch(trimmed) || GroupLabelWithoutContext.IsMatch(trimmed))
        {
            return false;
        }

        var lookup = NormalizeAlias(trimmed);
        return lookup is not ("покупка" or "чек" or "кассовый чек" or "расход" or "расходы")
            && lookup != NormalizeAlias(name);
    }

    internal static bool HasOnlyInsufficientTitle(string name, bool isIncome, string? purchaseTitle,
        string? originalPurchaseTitle, IReadOnlyList<CategoryAlias> tags)
    {
        var title = name.Trim();
        var insufficient = isIncome
            ? IncomeWithoutDetails.IsMatch(title)
            : CardPaymentWithoutDetails.IsMatch(title) || (purchaseTitle is null && MealWithoutContext.IsMatch(title)
                && !MayDescribePurchase(originalPurchaseTitle, title));
        if (!insufficient)
        {
            return false;
        }

        var lookup = NormalizeAlias(name);
        return tags.All(tag => tag.Lookup != lookup);
    }

    internal static IReadOnlyDictionary<string, string[]>? MatchAliases(string name, IReadOnlyList<CategoryAlias> tags)
    {
        if (tags.Count == 0)
        {
            return null;
        }

        var lookup = $" {NormalizeAlias(name)} ";
        var matches = tags.Where(tag => lookup.Contains($" {tag.Lookup} ", StringComparison.Ordinal))
            .DistinctBy(tag => (tag.Category, tag.Lookup))
            .OrderByDescending(tag => tag.Lookup.Length)
            .Take(6)
            .GroupBy(tag => tag.Category, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(tag => tag.Text).ToArray(), StringComparer.Ordinal);
        return matches.Count == 0 ? null : matches;
    }

    private static string NormalizeAlias(string value)
    {
        var text = value.Normalize(NormalizationForm.FormKD).ToLowerInvariant().Replace("đ", "dj", StringComparison.Ordinal);
        text = Regex.Replace(text, @"\p{M}+", "");
        return Regex.Replace(text, @"[^\p{L}\p{Nd}]+", " ").Trim();
    }

    internal sealed record CategoryAlias(string Category, string Text, string Lookup);

    private static readonly Regex ReceiptItemPrefix = new(
        @"^(?:(?:[0-9]{1,3}\s*[*:]+\s*)|\*)[0-9]{6,14}\s+(?=\p{L})", ReceiptTextOptions);
    private static readonly Regex ReceiptUnitSuffix = new(
        @"(?:\s*/\s*(?:KG|KOM|PCS)\s*/\s*[0-9]+|\s*\(\s*(?:K\s*O\s*M|KG|PCS)\s*\))\s*$", ReceiptTextOptions);
    private static readonly (Regex Pattern, string Meaning)[] ReceiptMeanings =
    [
        (new(@"\b(?:slano\s+pecivo)\b", ReceiptTextOptions), "несладкая выпечка"),
        (new(@"\b(?:slatko\s+pecivo)\b", ReceiptTextOptions), "сладкая выпечка"),
        (new(@"\bmatovilac\b", ReceiptTextOptions), "полевой салат, листовая зелень"),
        (new(@"\bgro(?:z|ž)(?:dj|d|đ)e\b", ReceiptTextOptions), "виноград"),
        (new(@"\b(?:lemilica|lemilice)\b", ReceiptTextOptions), "паяльник"),
        (new(@"\b(?:zica|žica)\s+tinol\b|\bza\s+lem(?:l?jen|njen)", ReceiptTextOptions), "расходник для пайки"),
        (new(@"\bosve(?:z|ž)\.?\s*prost|\bosve(?:z|ž)iva(?:c|č)\s+prostora\b", ReceiptTextOptions), "освежитель воздуха для помещения"),
        (new(@"\b(?:posteljina|posteljine|posteljinu)\b", ReceiptTextOptions), "постельное бельё"),
        (new(@"\b(?:jastuk|jastuci)\b", ReceiptTextOptions), "подушка"),
        (new(@"\b(?:salvete|salveta)\b", ReceiptTextOptions), "салфетки"),
        (new(@"\btiganj\b", ReceiptTextOptions), "сковорода"),
        (new(@"\b(?:zanoktice|zanoktica)\b", ReceiptTextOptions), "кутикула ногтей"),
        (new(@"\b(?:brijanje|brijanja)\b", ReceiptTextOptions), "бритьё"),
        (new(@"\bkajmak\b", ReceiptTextOptions), "молочный продукт каймак"),
        (new(@"\b(?:wine\s+vinegar|vinsk[oi]\s+(?:sir[ćc]e|ocat)|(?:sir[ćc]e|ocat)\s+vinsk[oi])\b", ReceiptTextOptions), "винный уксус"),
        (new(@"\bultrazvu[čc]n\p{L}*\s+kupk\p{L}*\b", ReceiptTextOptions), "ультразвуковой прибор для чистки"),
        (new(@"\belektronsk\p{L}*\s+cigaret\p{L}*\b", ReceiptTextOptions), "электронная сигарета"),
        (new(@"\b(?:vino|wine(?!\s+vinegar\b))\b", ReceiptTextOptions), "вино"),
        (new(@"^(?:bosiljak|bosiljka)\b", ReceiptTextOptions), "базилик, зелень"),
        (new(@"^(?:majonez|majoneza)\b", ReceiptTextOptions), "майонез, соус"),
        (new(@"\baptechn(?:yj|yy|iy|y|ii)\s+punkt\b", ReceiptTextOptions), "аптечный пункт"),
        (new(@"\b(?:gbuz(?:vo)?|гбуз(?:во)?)\b", ReceiptTextOptions), "бюджетное учреждение здравоохранения"),
        (new(@"\bzoolo(?:š|s)ki\s+vrt\b", ReceiptTextOptions), "зоопарк"),
        (new(@"\bpla(?:ž|z)ni\s+bar\b", ReceiptTextOptions), "пляжный бар"),
        (new(@"\b(?:caffe|cafe)\s+bar\b", ReceiptTextOptions), "кафе-бар"),
        (new(@"\bkop(?:i|y)centr\b", ReceiptTextOptions), "копировальный центр"),
        (new(@"\bsnekov(?:ii|yj|yy|iy|y)\s+apparat\b", ReceiptTextOptions), "торговый автомат для продажи снеков"),
        (new(@"\bsrb[il]javoz\b", ReceiptTextOptions), "сербский железнодорожный перевозчик"),
        (new(@"\b(?:sber[- ]?troyka|сбер[- ]?тройка)\b", ReceiptTextOptions), "Тройка, транспортная карта"),
        (new(@"^cha(?:j|y)na(?:a)?\s*bar(?:\s+(?:vladimir|moskva|moscow)\s+rus)?$", ReceiptTextOptions), "Чайнабар, кафе с чайными напитками"),
        (new(@"^biletn(?:aja|aya|aia)\s+kassa(?:\s+(?:vladimir|moskva|moscow)\s+rus)?$", ReceiptTextOptions), "билетная касса, тип билета не указан"),
        (new(@"\b(?:пицц[ау]|pizza)\s+la\s+trattoria\b(?=.*\b335\s*(?:г|гр|g)\b)", ReceiptTextOptions), "замороженный полуфабрикат в упаковке для разогрева дома"),
        (new(@"\bкогтерез(?:ы|а|ом|ка|ки|ку|кой)?\b", ReceiptTextOptions), "инструмент для подстригания когтей"),
        (new(@"^jabuk[ae]\b", ReceiptTextOptions), "яблоко, фрукт")
    ];

    private static readonly Regex BeerName = new(@"\b(?:pivo|beer|пив[оа])\b", ReceiptTextOptions);
    private static readonly Regex NoAlcohol = new(
        @"\b(?:bezalkohol\p{L}*|безалкоголь\p{L}*|alcohol[- ]free|non[- ]alcoholic)\b|(?<![\d.,])0[.,]0\s*%(?!\d)",
        ReceiptTextOptions);

    internal static (string Name, List<string>? Meanings) PrepareReceiptProduct(string name)
    {
        var title = name.Trim().Normalize(NormalizationForm.FormKC);
        var product = ReceiptItemPrefix.Replace(ReceiptUnitSuffix.Replace(title, ""), "").Trim();
        if (string.IsNullOrWhiteSpace(product))
        {
            return (name, null);
        }

        var meanings = ReceiptMeanings.Where(entry => entry.Pattern.IsMatch(product)).Select(entry => entry.Meaning).ToList();
        if (BeerName.IsMatch(product))
        {
            meanings.Add(NoAlcohol.IsMatch(product) ? "безалкогольное пиво" : "пиво");
        }

        return (product, meanings.Count == 0 ? null : meanings);
    }

    internal static IReadOnlyList<CategoryAlias> GetAliases(IEnumerable<LocalAiCategory> categories)
    {
        return categories.SelectMany(category => (category.Tags ?? [])
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .SelectMany(tag => tag.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Select(tag => new CategoryAlias(category.Name, tag, NormalizeAlias(tag))))
            .Where(alias => alias.Lookup.Length > 1).ToArray();
    }
}
