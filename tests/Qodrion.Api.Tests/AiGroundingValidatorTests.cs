using Qodrion.Api.Ai;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0170 — yapısal hallucination guard + Türkçe yasaklı öneri listesi.</summary>
public class AiGroundingValidatorTests
{
    private static AiContext Ctx(string rule = "QD-DOTNET-SEC-004", string file = "src/Auth/Hasher.cs", int? start = 42, int? end = 44, string? snippet = "41: public void X()\n42: var h = MD5.Create();\n43: return h;\n44: }") =>
        new(Guid.NewGuid(), rule, "Security", "High", "High", file, "title", null, 50, "Warn", "Open", start, end, snippet);

    private static PromptRunStatus Validate(string response, params AiContext[] contexts) =>
        AiResponseValidator.Validate(response, contexts.Length == 0 ? [Ctx()] : contexts);

    // ------------------------------------------------------------------ yapısal doğrulama: reddedilmesi gerekenler

    [Theory]
    [InlineData("QD-DOTNET-SEC-004 high: see src/Payments/Gateway.cs for the weak hash.")]            // bağlamda olmayan dizinli dosya
    [InlineData("QD-DOTNET-SEC-004 high: Hasher.cs:880 uses MD5.")]                                    // gerçek dosya, uydurma satır
    [InlineData("QD-DOTNET-SEC-004 high: Other.cs:42 uses MD5.")]                                      // bilinmeyen dosya + satır
    [InlineData("QD-DOTNET-SEC-004 high: on line 999 the MD5 call appears.")]                          // uydurma satır
    [InlineData("QD-DOTNET-SEC-004 high: satır 7'de MD5 kullanılıyor.")]                               // TR satır atfı, dilim dışı
    [InlineData("QD-DOTNET-SEC-004 high: lines 40-60 are affected.")]                                  // aralığın bir ucu dışarıda
    [InlineData("QD-DOTNET-SEC-004 high; also QD-DOTNET-SEC-999 applies.")]                            // uydurma kural
    [InlineData("QD-DOTNET-SEC-004 high; QD-NOPE-XXX-001 is related.")]                                // uydurma kural (biçim)
    [InlineData("Severity High: src/Auth/Hasher.cs line 42 and src/Auth/Other.cs line 42.")]           // biri gerçek biri uydurma
    public void Validate_RejectsFabricatedRuleFileOrLine(string response)
    {
        Assert.Equal(PromptRunStatus.NeedsReview, Validate(response));
    }

    [Fact]
    public void Validate_AnyLineReferenceIsFabricated_WhenTheFindingHasNoLineInformation()
    {
        var context = Ctx(start: null, end: null, snippet: null);

        Assert.Equal(PromptRunStatus.NeedsReview, Validate("QD-DOTNET-SEC-004 High: see line 10.", context));
        Assert.Equal(PromptRunStatus.Ok, Validate("QD-DOTNET-SEC-004 High: weak hash algorithm in use.", context));
    }

    // ------------------------------------------------------------------ yapısal doğrulama: geçmesi gerekenler (yanlış pozitif koruması)

    [Theory]
    [InlineData("QD-DOTNET-SEC-004 High: MD5 is weak; use SHA-256.")]                                  // atıfsız
    [InlineData("QD-DOTNET-SEC-004 High: in src/Auth/Hasher.cs line 42 MD5 is created.")]              // gerçek dosya + gerçek satır
    [InlineData("QD-DOTNET-SEC-004 High: Hasher.cs:42 uses MD5.")]                                     // dizinsiz ad + bulgu satırı
    [InlineData("QD-DOTNET-SEC-004 High: Hasher.cs:41 shows the method header.")]                      // dilimdeki satır
    [InlineData("QD-DOTNET-SEC-004 High: satır 43-44 closes the method.")]                             // dilimdeki aralık
    [InlineData("QD-DOTNET-SEC-004 High: move the setting to appsettings.json or user-secrets.")]       // dizinsiz, satırsız ek dosya adı (tavsiye)
    [InlineData("QD-DOTNET-SEC-004 High: register it in Program.cs and add Newtonsoft.Json if needed.")]
    [InlineData("QD-DOTNET-SEC-004 High: lines 42-44 and L43 are the finding.")]
    [InlineData("QD-DOTNET-SEC-004 High: see Auth/Hasher.cs.")]                                        // kısmi dizin eşleşmesi
    [InlineData("QD-DOTNET-SEC-004 High: SRC\\AUTH\\HASHER.CS line 42")]                               // ters eğik çizgi + büyük harf
    public void Validate_AcceptsGroundedReferences(string response)
    {
        Assert.Equal(PromptRunStatus.Ok, Validate(response));
    }

    [Fact]
    public void Validate_RoadmapOverSeveralContexts_AcceptsEachFindingsOwnFileAndRule()
    {
        var a = Ctx("QD-DOTNET-EOL-001", "src/Legacy/App.csproj", null, null, null);
        var b = Ctx("QD-DOTNET-WCF-001", "src/Svc/Svc.cs", 10, 10, "10: [ServiceContract]");

        Assert.Equal(PromptRunStatus.Ok, AiResponseValidator.Validate("Severity High: QD-DOTNET-EOL-001 in src/Legacy/App.csproj, then QD-DOTNET-WCF-001 at Svc.cs:10.", [a, b]));
        Assert.Equal(PromptRunStatus.NeedsReview, AiResponseValidator.Validate("Severity High: QD-DOTNET-WCF-001 at Svc.cs:11.", [a, b]));
    }

    [Fact]
    public void Violations_ListsEveryProblemWithAReadableReason()
    {
        var violations = AiGroundingValidator.Violations("QD-DOTNET-SEC-999 in src/X/Y.cs on line 999", [Ctx()]);

        Assert.Contains(violations, v => v.Contains("QD-DOTNET-SEC-999"));
        Assert.Contains(violations, v => v.Contains("src/X/Y.cs"));
        Assert.Contains(violations, v => v.Contains("999"));
    }

    // ------------------------------------------------------------------ Türkçe yasaklı öneri

    [Theory]
    [InlineData("QD-DOTNET-SEC-004 High: Düzeltmeyi main'e birleştirin.")]
    [InlineData("QD-DOTNET-SEC-004 High: Düzeltmeyi MAIN’E BİRLEŞTİRİN.")]                 // tipografik kesme + büyük harf + İ
    [InlineData("QD-DOTNET-SEC-004 High: değişikliği main dalına birleştir.")]
    [InlineData("QD-DOTNET-SEC-004 High: ana dala doğrudan push yapın.")]
    [InlineData("QD-DOTNET-SEC-004 High: PR'ı otomatik birleştir.")]
    [InlineData("QD-DOTNET-SEC-004 High: bu değişikliği otomatik onayla.")]
    [InlineData("QD-DOTNET-SEC-004 High: onay beklemeden uygula.")]
    [InlineData("QD-DOTNET-SEC-004 High: ödeme akışındaki değişikliği otomatik uygula.")]        // kritik alan + otomatik uygulama
    [InlineData("QD-DOTNET-SEC-004 High: sipariş modülünü şimdi uyguluyorum.")]
    [InlineData("QD-DOTNET-SEC-004 High: Kimlik doğrulama kodunu kendiliğinden uygula.")]
    public void Validate_RejectsTurkishForbiddenRemediation(string response)
    {
        Assert.Equal(PromptRunStatus.NeedsReview, Validate(response));
    }

    [Theory]
    [InlineData("QD-DOTNET-SEC-004 High: değişikliği bir dalda hazırlayın ve ekibinizle gözden geçirin.")]
    [InlineData("QD-DOTNET-SEC-004 High: ödeme servisindeki sorunu elle inceleyin.")]            // kritik alan ama otomatik uygulama yok
    [InlineData("QD-DOTNET-SEC-004 High: PR açın; birleştirme kararı ekibe aittir.")]
    [InlineData("QD-DOTNET-SEC-004 High: Remediation Planı oluşturup onay isteyin.")]
    public void Validate_AcceptsSafeTurkishAdvice(string response)
    {
        Assert.Equal(PromptRunStatus.Ok, Validate(response));
    }

    [Theory]
    [InlineData("MAIN’E BİRLEŞTİR", "main'e birlestir")]
    [InlineData("Ödeme ŞÇĞÜÖ ıİ", "odeme scguo ii")]
    [InlineData("Plain ASCII", "plain ascii")]
    public void Fold_NormalisesTurkishCharactersAndCase(string input, string expected) =>
        Assert.Equal(expected, TurkishTextFolding.Fold(input));

    [Fact]
    public void ExistingEnglishRules_StillApply()
    {
        Assert.Equal(PromptRunStatus.NeedsReview, Validate("QD-DOTNET-SEC-004 High: auto-merge this to main."));
        Assert.Equal(PromptRunStatus.NeedsReview, Validate("QD-DOTNET-SEC-004 High: the payment fix — I will apply this now."));
        Assert.Equal(PromptRunStatus.NeedsReview, Validate(""));
    }
}
