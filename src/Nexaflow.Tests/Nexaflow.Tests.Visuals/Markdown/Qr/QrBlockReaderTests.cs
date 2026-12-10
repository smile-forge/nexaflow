using Nexaflow.Tests.Fixtures;
using Nexaflow.Markdown.Matrix.Qr;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Matrix;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Settings;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown.Qr;

/// <summary>
/// The block body: which <c>key: value</c> lines are accepted, what each <c>type:</c> turns into, and
/// what the author is told when a line is wrong.
///
/// <para>
/// The payload assertions are the point of the type system, so they are written out in full rather
/// than checked for a substring: a Wi-Fi descriptor that forgets to escape a semicolon, or a vCard
/// missing its structured name, is exactly the failure that looks fine on screen and does nothing
/// when scanned.
/// </para>
/// </summary>
[TestClass]
public class QrBlockReaderTests
{
    private static QrBlock Parse(string source)
    {
        Assert.IsTrue(QrBlockReader.TryRead(MatrixParser.Parse(language: "qr", source:source), out var block, out var wrong), wrong.Reason);
        return block!;
    }

    private static string Rejects(string source)
    {
        Assert.IsFalse(QrBlockReader.TryRead(MatrixParser.Parse(language: "qr", source:source), out _, out var wrong), "expected a rejection");
        Assert.IsFalse(string.IsNullOrWhiteSpace(wrong.Reason), "a rejection should say why");
        return wrong.Reason;
    }

    // ΓöÇΓöÇ Payload types ΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇ

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Text_EncodesItsLineVerbatim() =>
        Assert.AreEqual("Hello from markdown.org", Parse(
            """
            type: text
            text: Hello from markdown.org
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Url_KeepsItsScheme_AndSuppliesOneWhenAbsent()
    {
        Assert.AreEqual("https://markdown.org/tools/", Parse(
            """
            type: url
            url: https://markdown.org/tools/
            """).Payload);

        // A bare host would otherwise scan as plain text and open nothing.
        Assert.AreEqual("https://markdown.org", Parse("type: url\nurl: markdown.org").Payload);

        // A colon is not proof of a scheme ΓÇö this one introduces a port.
        Assert.AreEqual("https://markdown.org:8080/x", Parse("type: url\nurl: markdown.org:8080/x").Payload);

        // A scheme this block does not model passes through untouched.
        Assert.AreEqual("mailto:hi@example.com", Parse("type: url\nurl: mailto:hi@example.com").Payload);
        Assert.AreEqual("tel:+15551234567", Parse("type: url\nurl: tel:+15551234567").Payload);
    }

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Email_PercentEncodesSubjectAndBody() =>
        Assert.AreEqual("mailto:hi@example.com?subject=Hello&body=Just%20scanned%20your%20code", Parse(
            """
            type: email
            email: hi@example.com
            subject: Hello
            body: Just scanned your code
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Phone_StripsTheSpacingAWrittenNumberCarries() =>
        Assert.AreEqual("tel:+15551234567", Parse(
            """
            type: phone
            phone: +1 (555) 123-4567
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Sms_UsesTheFormBothPhonesActOn() =>
        Assert.AreEqual("SMSTO:+15551234567:Hello there", Parse(
            """
            type: sms
            number: +15551234567
            message: Hello there
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Wifi_BuildsTheJoinDescriptor()
    {
        Assert.AreEqual("WIFI:T:WPA;S:MyNetwork;P:s3cr3t-pass;;", Parse(
            """
            type: wifi
            ssid: MyNetwork
            password: s3cr3t-pass
            security: WPA
            hidden: false
            """).Payload);

        // A hidden network has to say so, or the phone will not look for it.
        StringAssert.Contains(Parse(
            """
            type: wifi
            ssid: MyNetwork
            password: s3cr3t-pass
            hidden: true
            """).Payload, "H:true;");
    }

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Wifi_EscapesTheCharactersThatWouldEndAField() =>
        Assert.AreEqual(@"WIFI:T:WPA;S:Cafe\; Bar;P:a\:b\,c;;", Parse(
            """
            type: wifi
            ssid: Cafe; Bar
            password: a:b,c
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Wifi_WithNoPassword_IsAnOpenNetwork() =>
        Assert.AreEqual("WIFI:T:nopass;S:Guest;;", Parse(
            """
            type: wifi
            ssid: Guest
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Vcard_CarriesAStructuredNameAndTheOptionalFields()
    {
        string payload = Parse(
            """
            type: vcard
            name: Ada Lovelace
            org: Analytical Engines
            title: Engineer
            phone: +15551234567
            email: ada@example.com
            url: https://example.com
            address: 12 Baker St, London
            """).Payload;

        // No TYPE= parameters: the block says nothing about what kind of phone or email these are, and
        // the parameter syntax is the part of vCard that readers handle least consistently.
        Assert.AreEqual(
            "BEGIN:VCARD\r\n"
          + "VERSION:3.0\r\n"
          + "N:Lovelace;Ada;;;\r\n"
          + "FN:Ada Lovelace\r\n"
          + "ORG:Analytical Engines\r\n"
          + "TITLE:Engineer\r\n"
          + "TEL:+15551234567\r\n"
          + "EMAIL:ada@example.com\r\n"
          + "URL:https://example.com\r\n"
          + @"ADR:;;12 Baker St\, London;;;;" + "\r\n"
          + "END:VCARD\r\n",
            payload);
    }

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Vcard_OmitsWhatWasNotGiven()
    {
        string payload = Parse(
            """
            type: vcard
            name: Ada
            """).Payload;

        Assert.AreEqual("BEGIN:VCARD\r\nVERSION:3.0\r\nN:Ada;;;;\r\nFN:Ada\r\nEND:VCARD\r\n", payload);
    }

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Geo_IsTheCoordinatePair() =>
        Assert.AreEqual("geo:51.5074,-0.1278", Parse(
            """
            type: geo
            lat: 51.5074
            lng: -0.1278
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Event_BecomesACalendarEntry() =>
        // A bare VEVENT is read by some scanners and ignored by others; the VCALENDAR wrapper, with the
        // PRODID and VERSION that make it a valid iCalendar object, is what every calendar app takes.
        Assert.AreEqual(
            "BEGIN:VCALENDAR\r\n"
          + "VERSION:2.0\r\n"
          + "PRODID:-//Nexaflow//Markdown QR//EN\r\n"
          + "BEGIN:VEVENT\r\n"
          + "SUMMARY:Launch party\r\n"
          + "LOCATION:The Office\r\n"
          + "DTSTART:20260801T180000\r\n"
          + "DTEND:20260801T210000\r\n"
          + "END:VEVENT\r\n"
          + "END:VCALENDAR\r\n",
            Parse(
            """
            type: event
            title: Launch party
            location: The Office
            start: 2026-08-01T18:00
            end: 2026-08-01T21:00
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Crypto_IsThePaymentUri()
    {
        Assert.AreEqual("bitcoin:1BoatSLRHtKNngkdXEeobR76b53LETtpyT?amount=0.01", Parse(
            """
            type: crypto
            coin: bitcoin
            address: 1BoatSLRHtKNngkdXEeobR76b53LETtpyT
            amount: 0.01
            """).Payload);

        // A ticker names the same scheme.
        StringAssert.StartsWith(Parse(
            """
            type: crypto
            coin: ETH
            address: 0xabc
            """).Payload, "ethereum:");
    }

    // ΓöÇΓöÇ Settings ΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇ

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void Settings_DefaultWhenUnstated()
    {
        var block = Parse(
            """
            type: url
            url: https://markdown.org
            """);

        Assert.AreEqual(QrErrorCorrection.Medium, block.ErrorCorrection);
        Assert.AreEqual(QrBlock.DefaultCellSize, block.CellSize);
        Assert.AreEqual(QrBlock.DefaultMargin, block.Margin);
        Assert.IsNull(block.Settings.Dark);
        Assert.IsNull(block.Settings.Light);
    }

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void Settings_AreReadFromTheBlock()
    {
        var block = Parse(
            """
            type: url
            url: https://markdown.org
            ec: M
            cellSize: 4
            margin: 4
            dark: #000000
            light: #ffffff
            """);

        Assert.AreEqual(QrErrorCorrection.Medium, block.ErrorCorrection);
        Assert.AreEqual(4, block.CellSize);
        Assert.AreEqual(4, block.Margin);
        Assert.AreEqual(new HexColor(0xFF, 0x00, 0x00, 0x00), block.Settings.Dark);
        Assert.AreEqual(new HexColor(0xFF, 0xFF, 0xFF, 0xFF), block.Settings.Light);
    }

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void ErrorCorrection_AcceptsEveryLevel()
    {
        (string Letter, QrErrorCorrection Level)[] levels =
        [
            ("L", QrErrorCorrection.Low),
            ("m", QrErrorCorrection.Medium),
            ("Q", QrErrorCorrection.Quartile),
            ("h", QrErrorCorrection.High),
        ];

        foreach (var (letter, level) in levels)
            Assert.AreEqual(level, Parse($"type: text\ntext: x\nec: {letter}").ErrorCorrection);
    }

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void Colour_AcceptsShortHexAndAnAlphaChannel()
    {
        Assert.AreEqual(new HexColor(0xFF, 0xAA, 0xBB, 0xCC), Parse("type: text\ntext: x\ndark: #abc").Settings.Dark);
        Assert.AreEqual(new HexColor(0x80, 0x11, 0x22, 0x33), Parse("type: text\ntext: x\nlight: #80112233").Settings.Light);
        Assert.AreEqual(new HexColor(0xFF, 0x00, 0x00, 0x00), Parse("type: text\ntext: x\ndark: 000000").Settings.Dark);
    }

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void BlankLinesAndComments_AreSkipped() =>
        Assert.AreEqual("x", Parse(
            """
            # the poster's code

            type: text

            text: x
            """).Payload);

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void ValueKeepsEverythingAfterTheFirstColon() =>
        Assert.AreEqual("https://example.com/a:b?q=1:2", Parse(
            """
            type: url
            url: https://example.com/a:b?q=1:2
            """).Payload);

    // ΓöÇΓöÇ Diagnostics ΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇΓöÇ

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void MissingType_SaysWhatTheTypesAre() =>
        StringAssert.Contains(Rejects("text: hello"), "wifi");

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void UnknownType_NamesIt() =>
        StringAssert.Contains(Rejects("type: barcode\ntext: x"), "barcode");

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void MistypedSettingKey_IsRefused_NotIgnored()
    {
        // The failure this guards against is silent: a code that renders at the default size while the
        // author believes they changed it.
        StringAssert.Contains(Rejects("type: text\ntext: x\ncelsize: 8"), "celsize");
    }

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void FieldOfAnotherType_IsRefused() =>
        StringAssert.Contains(Rejects("type: url\nurl: https://x.test\nssid: Home"), "ssid");

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void MissingRequiredField_NamesIt() =>
        StringAssert.Contains(Rejects("type: wifi\npassword: hunter2"), "ssid");

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void LineWithoutAColon_IsRefused() =>
        StringAssert.Contains(Rejects("type: text\njust some prose"), "just some prose");

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void EmptyBlock_IsRefused() =>
        StringAssert.Contains(Rejects("   \n\n"), "empty");

    [TestMethod]
    [CoversNode("qr-block-syntax")]
    public void BadSettingValues_AreEachExplained()
    {
        StringAssert.Contains(Rejects("type: text\ntext: x\nec: Z"),           "L, M, Q or H");
        StringAssert.Contains(Rejects("type: text\ntext: x\ncellSize: huge"),  "whole number");
        StringAssert.Contains(Rejects("type: text\ntext: x\ncellSize: 0"),     "range");
        StringAssert.Contains(Rejects("type: text\ntext: x\nmargin: 99"),      "range");
        StringAssert.Contains(Rejects("type: text\ntext: x\ndark: reddish"),   "hex colour");
        StringAssert.Contains(Rejects("type: geo\nlat: 91\nlng: 0"),           "latitude");
        StringAssert.Contains(Rejects("type: event\ntitle: t\nstart: someday"), "date/time");
    }

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Epc_IsAnEpc069CreditTransfer() =>
        // The twelve elements in their fixed order, line-feed separated, with the trailing empty ones
        // dropped. Purpose and the structured reference are the two blanks in the middle.
        Assert.AreEqual(
            "BCD\n"
          + "002\n"
          + "1\n"
          + "SCT\n"
          + "BPOTBEB1\n"
          + "Red Cross\n"
          + "BE72000000001616\n"
          + "EUR1.00\n"
          + "\n"
          + "\n"
          + "Urgency fund",
            Parse(
            """
            type: epc
            name: Red Cross
            iban: BE72000000001616
            bic: BPOTBEB1
            amount: 1
            message: Urgency fund
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Epc_WithoutTheOptionalFields_StopsAtTheIban() =>
        // Version 002 is what makes a BIC-less payment legal, and everything after the IBAN is empty here,
        // so the whole tail goes.
        Assert.AreEqual("BCD\n002\n1\nSCT\n\nRed Cross\nBE72000000001616", Parse(
            """
            type: epc
            name: Red Cross
            iban: BE72000000001616
            """).Payload);

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Epc_SpacedIbanIsAccepted_AndACheckDigitTypoIsNot()
    {
        // Written the way it appears on a statement.
        StringAssert.Contains(Parse(
            """
            type: epc
            name: Red Cross
            iban: BE72 0000 0000 1616
            """).Payload, "BE72000000001616");

        // One digit changed: still the right shape, wrong check digits. This is the failure worth catching
        // before the code is drawn, because the symbol would scan perfectly and the payment would not.
        StringAssert.Contains(Rejects("type: epc\nname: Red Cross\niban: BE72000000001617"), "check digits");
    }

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Epc_RefusesWhatTheStandardCannotCarry()
    {
        StringAssert.Contains(Rejects("type: epc\nname: X\niban: BE72000000001616\nbic: NOPE"), "BIC");
        StringAssert.Contains(Rejects("type: epc\nname: X\niban: BE72000000001616\namount: 0"), "0.01");
        StringAssert.Contains(Rejects("type: epc\nname: X\niban: BE72000000001616\npurpose: TOOLONG"), "purpose");
        StringAssert.Contains(
            Rejects("type: epc\nname: X\niban: BE72000000001616\nreference: RF18\nmessage: hello"),
            "not both");
        StringAssert.Contains(
            Rejects($"type: epc\nname: {new string('n', 71)}\niban: BE72000000001616"), "70");
    }

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Mecard_IsTheCompactContactForm()
    {
        Assert.AreEqual("MECARD:N:Lovelace,Ada;TEL:+15551234567;EMAIL:ada@example.com;;", Parse(
            """
            type: mecard
            name: Ada Lovelace
            phone: +15551234567
            email: ada@example.com
            """).Payload);

        // The comma in N is a separator, so one inside a value has to be escaped or it splits the field.
        Assert.AreEqual(@"MECARD:N:Lovelace,Ada;ADR:12 Baker St\, London;;", Parse(
            """
            type: mecard
            name: Ada Lovelace
            address: 12 Baker St, London
            """).Payload);
    }

    [TestMethod]
    [CoversNode("qr-payloads")]
    public void Mecard_IsSmallerThanTheSameCardAsVcard()
    {
        // The reason to keep both: MECARD trades the organisation and job title for a smaller symbol.
        const string fields = "name: Ada Lovelace\nphone: +15551234567\nemail: ada@example.com";

        Assert.IsTrue(Parse($"type: mecard\n{fields}").Payload.Length
                    < Parse($"type: vcard\n{fields}").Payload.Length);

        // And it genuinely has no room for them, so asking is an error rather than a silent drop.
        StringAssert.Contains(Rejects("type: mecard\nname: Ada\norg: Analytical Engines"), "org");
    }
}
