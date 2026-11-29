using PixFix.Core.Templates;

namespace PixFix.Core.Tests;

public class TemplateRendererTests
{
    [Fact]
    public void ReplacesKnownPlaceholders()
    {
        var values = new Dictionary<string, string?>
        {
            [TemplatePlaceholders.CustomerNumber] = "00074",
            [TemplatePlaceholders.Reason] = "Drucker druckt nicht",
            [TemplatePlaceholders.Solution] = "Treiber neu installiert",
        };

        var result = TemplateRenderer.Render("L-Nr. {LNUM}: {WARUM} --> {LOESUNG}", values);

        Assert.Equal("L-Nr. 00074: Drucker druckt nicht --> Treiber neu installiert", result);
    }

    [Fact]
    public void KeepsUnknownPlaceholders()
    {
        var result = TemplateRenderer.Render("Hallo {NAME}", new Dictionary<string, string?>());

        Assert.Equal("Hallo {NAME}", result);
    }

    [Fact]
    public void NullValueBecomesEmpty()
    {
        var values = new Dictionary<string, string?> { [TemplatePlaceholders.Fax] = null };

        Assert.Equal("Fax: ", TemplateRenderer.Render("Fax: {FAX}", values));
    }

    [Fact]
    public void EveryListedPlaceholderIsReplaced()
    {
        var values = TemplatePlaceholders.All.ToDictionary(p => p.Name, p => (string?)("<" + p.Description + ">"));
        var template = string.Join(" ", TemplatePlaceholders.All.Select(p => p.Token));

        var result = TemplateRenderer.Render(template, values);

        Assert.DoesNotContain("{", result, StringComparison.Ordinal);
        Assert.Equal(9, TemplatePlaceholders.All.Count);
        Assert.Equal("{LNUM}", TemplatePlaceholders.All[0].Token);
    }

    [Fact]
    public void BillingMailDefaultBodyContainsExpectedPlaceholdersAndManualBrackets()
    {
        Assert.Contains("{LNUM}", BillingMailTemplate.DefaultBody, StringComparison.Ordinal);
        Assert.Contains("{DATUM}", BillingMailTemplate.DefaultBody, StringComparison.Ordinal);
        Assert.Contains("{UHRZEIT}", BillingMailTemplate.DefaultBody, StringComparison.Ordinal);
        Assert.Contains("{ID}", BillingMailTemplate.DefaultBody, StringComparison.Ordinal);
        Assert.Contains("{MINUTEN}", BillingMailTemplate.DefaultBody, StringComparison.Ordinal);
        Assert.Contains("Praxis [   ]", BillingMailTemplate.DefaultBody, StringComparison.Ordinal);
        Assert.Contains("[  ]€", BillingMailTemplate.DefaultBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "Bei Praxis[   ] L- [   ] wurde am [   ] um [   ] Uhr kostenpflichtiger Support in Form von FW durchgeführt.\r\n\r\n"
        + "Diese Leistung ist unter der ID [   ] dokumentiert.\r\n\r\n"
        + "Die aufgebrachte Arbeitszeit hierfür beträgt [  ] Minuten. Die Kosten hier betragen [  ]€.")]
    [InlineData(
        "Bei Praxis [   ] L- [   ] wurde am [   ] um [   ] Uhr kostenpflichtiger Support in Form von FW durchgeführt. \n \n"
        + "Diese Leistung ist unter der ID [   ] dokumentiert. \n \n"
        + "Die aufgebrachte Arbeitszeit hierfür beträgt [  ] Minuten. Die Kosten hier betragen [  ]€.\n")]
    public void UpgradeLegacyBodyReplacesUntouchedLegacyDefault(string legacyBody)
    {
        Assert.Equal(BillingMailTemplate.DefaultBody, BillingMailTemplate.UpgradeLegacyBody(legacyBody));
    }

    [Fact]
    public void UpgradeLegacyBodyPreservesCustomPrefixAndSuffixWhileReplacingKnownSlots()
    {
        const string customized =
            "Hallo Team,\r\n\r\n"
            + "Bei Praxis[   ] L- [   ] wurde am [   ] um [   ] Uhr kostenpflichtiger Support in Form von FW durchgeführt.\r\n\r\n"
            + "Diese Leistung ist unter der ID [   ] dokumentiert.\r\n\r\n"
            + "Die aufgebrachte Arbeitszeit hierfür beträgt [  ] Minuten. Die Kosten hier betragen [  ]€.\r\n\r\n"
            + "Viele Grüße";

        var upgraded = BillingMailTemplate.UpgradeLegacyBody(customized);

        Assert.StartsWith("Hallo Team,", upgraded, StringComparison.Ordinal);
        Assert.EndsWith("Viele Grüße", upgraded, StringComparison.Ordinal);
        Assert.Contains("L- {LNUM}", upgraded, StringComparison.Ordinal);
        Assert.Contains("wurde am {DATUM} um {UHRZEIT} Uhr", upgraded, StringComparison.Ordinal);
        Assert.Contains("unter der ID {ID}", upgraded, StringComparison.Ordinal);
        Assert.Contains("beträgt {MINUTEN} Minuten", upgraded, StringComparison.Ordinal);
        Assert.Contains("Praxis[   ]", upgraded, StringComparison.Ordinal);
        Assert.Contains("[  ]€", upgraded, StringComparison.Ordinal);
    }

    [Fact]
    public void UpgradeLegacyBodyLeavesUnrelatedCustomBodyUnchangedAndIsIdempotent()
    {
        const string custom = "Eigener Text ohne Alt-Vorlage [notiz].";

        Assert.Equal(custom, BillingMailTemplate.UpgradeLegacyBody(custom));
        Assert.Equal(BillingMailTemplate.DefaultBody, BillingMailTemplate.UpgradeLegacyBody(BillingMailTemplate.DefaultBody));
        Assert.Equal(BillingMailTemplate.DefaultBody, BillingMailTemplate.UpgradeLegacyBody("   "));
        Assert.Equal(BillingMailTemplate.DefaultBody, BillingMailTemplate.UpgradeLegacyBody(null));
    }
}
