using PixFix.Core.Calls;
using PixFix.Core.Templates;

namespace PixFix.Core.Tests;

public class CallRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static Call NewCall() => new() { Id = "c", CreatedUtc = Now, UpdatedUtc = Now };

    [Theory]
    [InlineData("0351 / 889-06 10", "003518890610")]
    [InlineData("+49 351 8890610", "0+493518890610")]
    [InlineData("  ", null)]
    [InlineData("keine", null)]
    public void DialStringKeepsDigitsAndPrefixesZero(string number, string? expected)
    {
        Assert.Equal(expected, CallRules.DialString(number));
    }

    [Fact]
    public void PhoneOptionsSkipEmptyNumbersAndPreferAlternative()
    {
        var call = NewCall() with { Phone1 = "1", Mobile = "2", CallbackTarget = "Mobil" };

        Assert.Equal(new[] { "Tel.", "Mobil" }, CallRules.PhoneOptions(call).Select(o => o.Label));
        Assert.Equal("Mobil", CallRules.PreferredPhoneLabel(call));
        Assert.Equal(CallRules.AlternativeNumberLabel, CallRules.PreferredPhoneLabel(call with { AlternativePhone = "3" }));
    }

    [Fact]
    public void EmailAddressFollowsTarget()
    {
        var call = NewCall() with { Email1 = "a@x.invalid", Email2 = "b@x.invalid" };

        Assert.Equal("b@x.invalid", CallRules.EmailAddress(call with { EmailTarget = "E-Mail2" }));
        Assert.Equal("a@x.invalid", CallRules.EmailAddress(call with { EmailTarget = "E-Mail" }));
        Assert.Equal("b@x.invalid", CallRules.EmailAddress(call with { Email1 = "", EmailTarget = "E-Mail" }));
        Assert.Null(CallRules.EmailAddress(NewCall()));
    }

    [Fact]
    public void TemplateUsesCallFields()
    {
        var call = NewCall() with { CustomerNumber = "00074", CustomerId = "1888", ReasonText = "KIM", SolutionText = "erklärt" };

        Assert.Equal("L 00074 / 1888: KIM --> erklärt", CallRules.ApplyTemplate(call, "L {LNUM} / {ID}: {WARUM} --> {LOESUNG}"));
    }

    [Fact]
    public void CobraTextJoinsReasonAndWork()
    {
        Assert.Equal("Drucker geht nicht --> Treiber neu", CallRules.CobraText("Drucker\r\ngeht   nicht", " Treiber neu "));
        Assert.Equal("nur Grund", CallRules.CobraText("nur Grund", ""));
        Assert.Equal(string.Empty, CallRules.CobraText(null, null));
    }

    [Fact]
    public void AppendNotesAddsWithSpace()
    {
        Assert.Equal("NE,", CallRules.AppendNotes("", "NE,"));
        Assert.Equal("Notiz NE,", CallRules.AppendNotes("Notiz  ", " NE,"));
        Assert.Equal("Notiz", CallRules.AppendNotes("Notiz", "  "));
    }

    [Fact]
    public void BillableCallNeedsTimesBeforeDone()
    {
        var call = NewCall() with { IsBillable = true };

        Assert.Equal("Start- und Endzeit", CallRules.CheckStatusChange(call, CallStatus.Done).MissingBillingTime);
        Assert.Equal("Endzeit", CallRules.CheckStatusChange(call with { BillingStartUtc = Now }, CallStatus.Done).MissingBillingTime);

        var complete = CallRules.CheckStatusChange(call with { BillingStartUtc = Now, BillingEndUtc = Now.AddMinutes(9) }, CallStatus.Done);
        Assert.False(complete.IsBlocked);
        Assert.True(complete.AskInvoiceMail);

        Assert.False(CallRules.CheckStatusChange(NewCall(), CallStatus.Done).AskInvoiceMail);
        Assert.True(CallRules.CheckStatusChange(NewCall(), CallStatus.CallBackLater).NeedsReminder);
    }

    [Fact]
    public void ApplyStatusSetsReminderAndCompletion()
    {
        var reminder = Now.AddMinutes(30);
        var later = CallRules.ApplyStatus(NewCall(), CallStatus.CallBackLater, reminder, Now);
        Assert.True(later.ReminderActive);
        Assert.Equal(reminder, later.ReminderUtc);
        Assert.Null(later.CompletedUtc);

        var done = CallRules.ApplyStatus(later, CallStatus.Done, null, Now.AddHours(1));
        Assert.False(done.ReminderActive);
        Assert.Null(done.ReminderUtc);
        Assert.Equal(Now.AddHours(1), done.CompletedUtc);

        var stillDone = CallRules.ApplyStatus(done, CallStatus.Done, null, Now.AddHours(2));
        Assert.Equal(Now.AddHours(1), stillDone.CompletedUtc);

        Assert.Null(CallRules.ApplyStatus(done, CallStatus.InProgress, null, Now).CompletedUtc);
        Assert.Throws<ArgumentException>(() => CallRules.ApplyStatus(NewCall(), CallStatus.CallBackTomorrow, null, Now));
    }

    [Fact]
    public void DefaultReminderIsIn30MinutesOrTomorrowAt9()
    {
        var nowLocal = new DateTime(2026, 11, 27, 14, 10, 0);

        Assert.Equal(new DateTime(2026, 11, 27, 14, 40, 0), CallRules.DefaultReminderLocal(NewCall(), false, nowLocal, Berlin));
        Assert.Equal(new DateTime(2026, 11, 28, 9, 0, 0), CallRules.DefaultReminderLocal(NewCall(), true, nowLocal, Berlin));

        var existing = NewCall() with { Status = CallStatus.CallBackLater, ReminderActive = true, ReminderUtc = new DateTimeOffset(2026, 11, 27, 15, 0, 0, TimeSpan.Zero) };
        Assert.Equal(new DateTime(2026, 11, 27, 16, 0, 0), CallRules.DefaultReminderLocal(existing, false, nowLocal, Berlin));
    }

    [Fact]
    public void RemindersAreDueInOrderAndCanBeHandled()
    {
        var a = NewCall() with { Id = "a", ReminderActive = true, ReminderUtc = Now.AddMinutes(-5), Status = CallStatus.CallBackLater };
        var b = NewCall() with { Id = "b", ReminderActive = true, ReminderUtc = Now.AddMinutes(-10), Status = CallStatus.CallBackLater };
        var future = NewCall() with { Id = "f", ReminderActive = true, ReminderUtc = Now.AddMinutes(5) };

        Assert.Equal("b", CallRules.NextDueReminder(new[] { a, b, future }, Now)!.Id);
        Assert.Null(CallRules.NextDueReminder(new[] { future }, Now));

        var ok = CallRules.AcknowledgeReminder(b, Now);
        Assert.False(ok.ReminderActive);
        Assert.Equal(CallStatus.InProgress, ok.Status);

        var snoozed = CallRules.SnoozeReminder(b, TimeSpan.FromMinutes(10), Now);
        Assert.Equal(Now.AddMinutes(10), snoozed.ReminderUtc);
        Assert.Equal(CallStatus.CallBackLater, snoozed.Status);
    }

    [Fact]
    public void PendingRemindersTodayIncludesOverdueAndLaterTodayButNotTomorrow()
    {
        // Now = 27.11. 10:00 UTC = 11:00 in Berlin; der Tag endet um 23:00 UTC.
        var overdue = NewCall() with { Id = "overdue", ReminderActive = true, ReminderUtc = Now.AddHours(-2), Status = CallStatus.CallBackLater };
        var evening = NewCall() with { Id = "evening", ReminderActive = true, ReminderUtc = Now.AddHours(12).AddMinutes(59), Status = CallStatus.CallBackLater };
        var tomorrow = NewCall() with { Id = "tomorrow", ReminderActive = true, ReminderUtc = Now.AddHours(13), Status = CallStatus.CallBackTomorrow };
        var inactive = NewCall() with { Id = "inactive", ReminderActive = false, ReminderUtc = Now.AddHours(1) };
        var done = NewCall() with { Id = "done", ReminderActive = true, ReminderUtc = Now.AddHours(1), Status = CallStatus.Done };

        var pending = CallRules.PendingRemindersToday(new[] { evening, tomorrow, inactive, done, overdue }, Now, Berlin);

        Assert.Equal(new[] { "overdue", "evening" }, pending.Select(c => c.Id));
    }

    [Fact]
    public void TemplateUsesBillingDateTimeAndMinutes()
    {
        // 2026-11-27 10:15 UTC = 11:15 in Europe/Berlin (UTC+1).
        var start = new DateTimeOffset(2026, 11, 27, 10, 15, 0, TimeSpan.Zero);
        var call = NewCall() with
        {
            CustomerNumber = "00074",
            CustomerId = "1888",
            BillingStartUtc = start,
            BillingEndUtc = start.AddMinutes(23),
        };

        var rendered = CallRules.ApplyTemplate(call, BillingMailTemplate.DefaultBody, Berlin);

        Assert.Equal(
            "Bei Praxis [   ] L- 00074 wurde am 27.11.2026 um 11:15 Uhr kostenpflichtiger Support in Form von FW durchgeführt.\r\n\r\n"
            + "Diese Leistung ist unter der ID 1888 dokumentiert.\r\n\r\n"
            + "Die aufgebrachte Arbeitszeit hierfür beträgt 23 Minuten. Die Kosten hier betragen [  ]€.",
            rendered);
    }

    [Fact]
    public void TemplateFallsBackToReceivedThenCreatedAndLeavesMinutesEmptyWithoutEnd()
    {
        var received = new DateTimeOffset(2026, 7, 15, 8, 5, 0, TimeSpan.Zero); // 10:05 in Berlin (CEST, UTC+2)
        var withReceived = NewCall() with { ReceivedUtc = received };
        Assert.Equal("15.07.2026 10:05 []", CallRules.ApplyTemplate(withReceived, "{DATUM} {UHRZEIT} [{MINUTEN}]", Berlin));

        // CreatedUtc = Now (2026-11-27 10:00 UTC = 11:00 Berlin)
        Assert.Equal("27.11.2026 11:00 []", CallRules.ApplyTemplate(NewCall(), "{DATUM} {UHRZEIT} [{MINUTEN}]", Berlin));
    }
}
