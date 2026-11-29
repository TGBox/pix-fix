using System.Text.RegularExpressions;

namespace PixFix.Core.Templates;

/// <summary>
/// Default billing email template and migration helper for legacy PixFix 69 empty-bracket defaults.
/// </summary>
public static partial class BillingMailTemplate
{
    /// <summary>
    /// Unified default billing email body using call placeholders (<c>{LNUM}</c>, <c>{DATUM}</c>, <c>{UHRZEIT}</c>,
    /// <c>{ID}</c>, <c>{MINUTEN}</c>); practice name and cost brackets remain for manual input.
    /// </summary>
    public const string DefaultBody =
        "Bei Praxis [   ] L- {LNUM} wurde am {DATUM} um {UHRZEIT} Uhr kostenpflichtiger Support in Form von FW durchgeführt.\r\n\r\n"
        + "Diese Leistung ist unter der ID {ID} dokumentiert.\r\n\r\n"
        + "Die aufgebrachte Arbeitszeit hierfür beträgt {MINUTEN} Minuten. Die Kosten hier betragen [  ]€.";

    [GeneratedRegex(
        @"^\s*Bei Praxis\s*\[\s*\]\s*L-\s*\[\s*\]\s*wurde am\s*\[\s*\]\s*um\s*\[\s*\]\s*Uhr kostenpflichtiger Support in Form von FW durchgeführt\.\s*\r?\n\s*\r?\n\s*Diese Leistung ist unter der ID\s*\[\s*\]\s*dokumentiert\.\s*\r?\n\s*\r?\n\s*Die aufgebrachte Arbeitszeit hierfür beträgt\s*\[\s*\]\s*Minuten\.\s*Die Kosten hier betragen\s*\[\s*\]\s*€\.\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex UntouchedLegacyDefaultPattern();

    [GeneratedRegex(@"L-\s*\[\s*\]", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyCustomerNumberPattern();

    [GeneratedRegex(@"wurde am\s*\[\s*\]\s*um\s*\[\s*\]\s*Uhr", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyDateTimePattern();

    [GeneratedRegex(@"unter der ID\s*\[\s*\]", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyIdPattern();

    [GeneratedRegex(@"beträgt\s*\[\s*\]\s*Minuten", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyMinutesPattern();

    /// <summary>
    /// Replaces legacy PixFix 69 empty-bracket placeholders in <paramref name="body"/> with real template placeholders,
    /// returning <see cref="DefaultBody"/> when blank or matching the untouched legacy default.
    /// </summary>
    public static string UpgradeLegacyBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body) || UntouchedLegacyDefaultPattern().IsMatch(body))
        {
            return DefaultBody;
        }

        var upgraded = LegacyCustomerNumberPattern().Replace(body, "L- {LNUM}");
        upgraded = LegacyDateTimePattern().Replace(upgraded, "wurde am {DATUM} um {UHRZEIT} Uhr");
        upgraded = LegacyIdPattern().Replace(upgraded, "unter der ID {ID}");
        upgraded = LegacyMinutesPattern().Replace(upgraded, "beträgt {MINUTEN} Minuten");
        return upgraded;
    }
}
