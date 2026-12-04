using Qodrion.Api.Ai;
using Qodrion.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0170 — redaction birim testleri: POZİTİF korpus (maskelenmeli) ve NEGATİF korpus (dokunulmamalı).</summary>
public class SecretRedactorTests
{
    private const string Jwt = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIiwibmFtZSI6IkpvaG4ifQ.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c";

    // ------------------------------------------------------------------ pozitif

    [Theory]
    [InlineData("var t = \"" + Jwt + "\";", Jwt)]
    [InlineData("Authorization: Bearer abcDEF123456789xyz", "abcDEF123456789xyz")]
    [InlineData("curl -H 'authorization: BEARER a.b-c_d~e+f/g=hijklmn'", "a.b-c_d~e+f/g=hijklmn")]
    [InlineData("https://admin:Sup3rS3cret@db.internal:5432/app", "Sup3rS3cret")]
    [InlineData("amqp://guest:guest123@rabbit/", "guest123")]
    [InlineData("Server=db;Database=app;User Id=svc_account;Password=Pw0rd!xyz;", "svc_account")]
    [InlineData("Server=db;Database=app;Uid=root;Pwd=hunter22x;", "hunter22x")]
    [InlineData("DefaultEndpointsProtocol=https;AccountName=a;AccountKey=abcdEFGH1234==;", "abcdEFGH1234==")]
    [InlineData("SharedAccessKey=Zm9vYmFyYmF6cXV4", "Zm9vYmFyYmF6cXV4")]
    [InlineData("\"client_secret\": \"s3cr3t-value\"", "s3cr3t-value")]
    [InlineData("TC: 10000000146", "10000000146")]                         // geçerli T.C. kimlik no (sağlama toplamı doğru)
    [InlineData("kimlik=10000000146;", "10000000146")]
    [InlineData("IBAN: TR330006100519786457841326", "TR330006100519786457841326")]
    [InlineData("IBAN: TR33 0006 1005 1978 6457 8413 26", "0006 1005 1978 6457 8413 26")]
    [InlineData("pay to GB82 WEST 1234 5698 7654 32 today", "WEST 1234 5698 7654 32")]
    [InlineData("DE89370400440532013000", "DE89370400440532013000")]
    [InlineData("contact ali.veli@sirket.com.tr", "ali.veli@sirket.com.tr")]
    [InlineData("AKIAIOSFODNN7EXAMPLE", "AKIAIOSFODNN7EXAMPLE")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIEow\n-----END RSA PRIVATE KEY-----", "MIIEow")]
    public void Redact_MasksSensitiveValues(string input, string secret)
    {
        var result = SecretRedactor.Redact(input);

        Assert.True(result.RedactionApplied);
        Assert.DoesNotContain(secret, result.Text);
        Assert.Contains(SecretRedactor.Placeholder, result.Text);
    }

    [Fact]
    public void Redact_ConnectionString_KeepsKeyNames_ButMasksUserAndPassword()
    {
        var result = SecretRedactor.Redact("Server=db;Database=app;User Id=svc;Password=Pw0rd!xyz;");

        Assert.Equal("Server=db;Database=app;User Id=[REDACTED];Password=[REDACTED];", result.Text);
        Assert.Equal(2, result.MatchCount);
    }

    [Fact]
    public void Redact_UrlCredential_KeepsSchemeAndHost()
    {
        Assert.Equal("postgres://[REDACTED]@db.internal/app", SecretRedactor.Redact("postgres://svc:pw1234@db.internal/app").Text);
    }

    [Fact]
    public void Redact_BearerToken_KeepsTheKeyword()
    {
        Assert.Equal("Authorization: Bearer [REDACTED]", SecretRedactor.Redact("Authorization: Bearer abcDEF123456789xyz").Text);
    }

    [Fact]
    public void Redact_IbanIsMaskedAsAWhole_NotLeavingTheTrailingGroup()
    {
        Assert.Equal("IBAN: [REDACTED]", SecretRedactor.Redact("IBAN: TR33 0006 1005 1978 6457 8413 26").Text);
    }

    // ------------------------------------------------------------------ negatif

    [Theory]
    [InlineData("var count = 12345678901;")]                        // 11 hane ama sağlama toplamı tutmuyor
    [InlineData("order id 98765432109 shipped")]                    // sıradan 11 haneli sayı
    [InlineData("phone 05321234567")]                               // 0 ile başlayan: TC değil
    [InlineData("timestamp=1733400000123")]                         // 13 hane: öncesi/sonrası rakam
    [InlineData("TR12 3456 7890 1234 5678 9012 34")]                // IBAN biçiminde ama mod-97 tutmuyor
    [InlineData("see ISO20022 and TR34 spec")]                      // IBAN biçimine benzeyen sıradan metin
    [InlineData("eyJ is the base64 of {\" prefix")]                 // tek başına eyJ: JWT değil
    [InlineData("a.b.c version 1.2.3")]
    [InlineData("Bearer")]                                          // anahtar kelime tek başına
    [InlineData("bearer of bad news")]                              // kısa/sıradan sözcükler
    [InlineData("http://localhost:8080/api/users")]                 // kimlik bilgisi yok
    [InlineData("Server=db;Database=app;Integrated Security=true;")]
    [InlineData("public int UserIdCount = 5;")]                     // user id sözcüğü ama atama biçimi değil
    [InlineData("Guid 3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("var x = items.Where(i => i.Active).ToList();")]
    [InlineData("// TODO: refactor order service")]
    [InlineData("")]
    public void Redact_LeavesOrdinaryContentUntouched(string input)
    {
        var result = SecretRedactor.Redact(input);

        Assert.False(result.RedactionApplied);
        Assert.Equal(0, result.MatchCount);
        Assert.Equal(input, result.Text);
    }

    // ------------------------------------------------------------------ sağlama toplamı doğrulayıcıları

    [Theory]
    [InlineData("10000000146", true)]
    [InlineData("10000000147", false)]  // son hane yanlış
    [InlineData("10000000156", false)]  // 10. hane yanlış
    [InlineData("00000000000", false)]
    [InlineData("1000000014", false)]   // 10 hane
    [InlineData("100000001466", false)] // 12 hane
    [InlineData("1000000014a", false)]
    public void TcKimlik_ChecksumIsEnforced(string value, bool valid) => Assert.Equal(valid, SecretRedactor.IsValidTcKimlik(value));

    [Theory]
    [InlineData("TR330006100519786457841326", true)]
    [InlineData("tr33 0006 1005 1978 6457 8413 26", true)]
    [InlineData("GB82WEST12345698765432", true)]
    [InlineData("GB82WEST12345698765433", false)]
    [InlineData("TR33", false)]
    [InlineData("TR33000610051978645784132", false)] // bir hane eksik
    public void Iban_Mod97IsEnforced(string value, bool valid) => Assert.Equal(valid, SecretRedactor.IsValidIban(value));

    [Fact]
    public void Redact_IsIdempotent()
    {
        var once = SecretRedactor.Redact("Bearer abcDEF123456789xyz and TC 10000000146 and a@b.com").Text;
        var twice = SecretRedactor.Redact(once);

        Assert.Equal(once, twice.Text);
        Assert.False(twice.RedactionApplied);
    }

    [Fact]
    public void ApiMiddleware_DelegatesToTheSharedRedactor()
    {
        var viaApi = RedactionMiddleware.Redact("IBAN TR330006100519786457841326");

        Assert.True(viaApi.RedactionApplied);
        Assert.Equal(1, viaApi.MatchCount);
        Assert.DoesNotContain("TR33", viaApi.Text);
    }
}
