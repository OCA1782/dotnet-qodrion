/**
 * QODR-0150 — kullanıcı geri bildirimi: AI yapılandırılmadan da
 * "Açıkla"/"Remediation Öner" alanlarının SonarQube/Git/TFS tarzı
 * detaylı-görsel bir çıktı vermesi isteniyor; sonrasında bu referansın
 * daha da kapsamlı olması ve görsel akış/diyagram içermesi istendi.
 * SonarQube'un kendi kural sayfaları da AI üretimi değildir — her kural
 * için önceden yazılmış, statik bir referans içerir. Bu dosya aynı
 * deseni uygular: `BuiltInRuleCatalog.cs`'teki 36 kuralın her biri için
 * elle yazılmış, anında ve her zaman kullanılabilir (AI/ağ çağrısı
 * gerektirmeyen) kapsamlı bir referans. Kod örnekleri kasıtlı olarak
 * genel/illüstratiftir — Qodrion gerçek kaynak kodu hiçbir zaman API'ye
 * taşımadığı için (bkz. `AiContextBuilder.cs`), bu örnekler kullanıcının
 * gerçek kodu DEĞİLDİR, yalnızca bu kural tipi için tipik bir örnektir.
 */

export type RuleCodeExample = { lang: string; code: string };

export type RuleRiskFlow = {
  rootCause: string;
  vulnerability: string;
  potentialConsequence: string;
  recommendedAction: string;
};

export type RuleKnowledge = {
  whatItMeans: string;
  whyItMatters: string;
  howDetected: string;
  realWorldImpact: string;
  references: string[];
  riskFlow: RuleRiskFlow;
  badExample: RuleCodeExample;
  goodExample: RuleCodeExample;
  solutionSteps: string[];
  verification: string;
  impact: string;
  rollback: string;
};

export const RULE_KNOWLEDGE_BASE: Record<string, RuleKnowledge> = {
  "QD-DOTNET-ARCH-001": {
    whatItMeans:
      "Controller action metodu, HTTP isteğini bir application/service katmanına yönlendirmek yerine doğrudan iş kuralları (hesaplama, karar verme, doğrulama mantığı) içeriyor.",
    whyItMatters:
      "Business logic controller'da kaldığında test edilmesi zorlaşır (HTTP context'e bağımlı hale gelir), farklı giriş noktalarından (ör. bir background job) tekrar kullanılamaz ve katmanlar arası sorumluluk ayrımı bozulur.",
    howDetected:
      "Qodrion'un Roslyn tabanlı mimari analizörü, bir Controller action metodunun gövdesinde doğrudan koşullu iş kuralı ifadeleri (ör. fiyat/limit hesaplamaları) tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Örneğin bir indirim kuralı yalnızca controller'da yaşıyorsa, aynı kuralın bir mobil API'den veya zamanlanmış bir job'dan da uygulanması gerektiğinde kod kopyalanır ve zamanla iki yer farklı davranmaya başlar.",
    references: ["SOLID — Single Responsibility Principle"],
    riskFlow: {
      rootCause: "İş kuralı controller'a yazılmış",
      vulnerability: "Mantık HTTP context'ine bağımlı hale geliyor",
      potentialConsequence: "Kod tekrarı ve tutarsız iş kuralı uygulamaları",
      recommendedAction: "Mantığı bir service katmanına taşı",
    },
    badExample: {
      lang: "csharp",
      code: `[HttpPost]
public IActionResult CreateOrder(OrderDto dto)
{
    if (dto.Items.Sum(i => i.Price * i.Quantity) > 10000 && !dto.CustomerIsVip)
        return BadRequest("Limit exceeded");
    // ... doğrudan DbContext ile kayıt
    return Ok();
}`,
    },
    goodExample: {
      lang: "csharp",
      code: `[HttpPost]
public async Task<IActionResult> CreateOrder(OrderDto dto)
{
    var result = await _orderService.CreateAsync(dto);
    return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
}`,
    },
    solutionSteps: [
      "İş kuralını içeren kod bloğunu controller'dan bir service/use-case sınıfına taşıyın.",
      "Service'i bir arayüz (ör. IOrderService) üzerinden controller'a enjekte edin.",
      "Controller action'ını yalnızca istek/yanıt dönüşümü yapacak şekilde sadeleştirin.",
      "Taşınan iş kuralı için service katmanında bağımsız unit testler yazın.",
    ],
    verification:
      "Controller action'ı artık yalnızca servis çağrısı + HTTP yanıtı içermeli; iş kuralının kendisi service'in unit testleriyle doğrulanabilir olmalı.",
    impact: "Mantığı bir service/use-case sınıfına taşımak orta vadede test edilebilirliği artırır ama ek bir sınıf/arayüz gerektirir.",
    rollback: "Davranış aynı kalırsa geri almak tek bir commit'i revert etmek kadar basittir.",
  },

  "QD-DOTNET-ARCH-002": {
    whatItMeans:
      "Controller, bir Application/Service katmanını atlayıp doğrudan bir Repository veya DbContext'e erişiyor.",
    whyItMatters:
      "Bu, katmanlar arası soyutlamayı ortadan kaldırır; iş kuralları dağılır ve repository'nin birden fazla yerden tutarsız şekilde kullanılması riski artar.",
    howDetected:
      "Analiz, bir Controller sınıfının alanlarında/constructor'ında doğrudan bir Repository arayüzü veya DbContext tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Birden fazla controller aynı repository'yi farklı şekillerde kullanmaya başlarsa, veri erişim kuralları (ör. soft-delete filtreleme) bazı yerlerde uygulanıp bazılarında unutulabilir.",
    references: ["Layered Architecture pattern"],
    riskFlow: {
      rootCause: "Controller repository'ye doğrudan bağlı",
      vulnerability: "Katmanlar arası soyutlama kayboluyor",
      potentialConsequence: "Tutarsız veri erişim kuralları",
      recommendedAction: "Aradaki service katmanını ekle",
    },
    badExample: {
      lang: "csharp",
      code: `public class OrdersController : ControllerBase
{
    private readonly IOrderRepository _repo;
    public IActionResult Get(int id) => Ok(_repo.GetById(id));
}`,
    },
    goodExample: {
      lang: "csharp",
      code: `public class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;
    public IActionResult Get(int id) => Ok(_orderService.GetById(id));
}`,
    },
    solutionSteps: [
      "Repository çağrısını saran bir service/use-case metodu oluşturun.",
      "Controller'ı repository yerine bu yeni service'e bağımlı hale getirin.",
      "Veri erişim kurallarını (filtreleme, yetkilendirme) service katmanında merkezileştirin.",
    ],
    verification: "Controller sınıfında artık doğrudan bir Repository/DbContext referansı bulunmamalı.",
    impact: "Bir ara (service) katman eklemek davranışı değiştirmez, yalnızca çağrı zincirine bir adım ekler.",
    rollback: "Service katmanı repository'yi birebir sarmaladığı sürece geri alınması düşük risklidir.",
  },

  "QD-DOTNET-ARCH-003": {
    whatItMeans:
      "Application katmanındaki bir sınıf, bir interface yerine Infrastructure katmanındaki somut (concrete) bir sınıfa doğrudan bağımlı.",
    whyItMatters:
      "Bu, Dependency Inversion ilkesini ihlal eder; Application katmanı Infrastructure'daki bir değişiklikten doğrudan etkilenir ve unit test'lerde taklit edilmesi (mock) zorlaşır.",
    howDetected:
      "Analiz, Application katmanındaki bir sınıfın alan/parametre tipinin Infrastructure projesinde tanımlı somut bir sınıf olduğunu (bir arayüz değil) tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "E-posta sağlayıcısı değiştirildiğinde (ör. SMTP'den SendGrid'e), somut sınıfa bağımlı olan her Application sınıfının da değiştirilmesi gerekir.",
    references: ["SOLID — Dependency Inversion Principle"],
    riskFlow: {
      rootCause: "Application somut Infrastructure sınıfına bağımlı",
      vulnerability: "Dependency Inversion ilkesi ihlal ediliyor",
      potentialConsequence: "Altyapı değişikliği Application'ı kırıyor",
      recommendedAction: "Aradaki arayüzü tanımla",
    },
    badExample: {
      lang: "csharp",
      code: `public class OrderService
{
    private readonly SqlServerEmailSender _emailSender; // concrete class
}`,
    },
    goodExample: {
      lang: "csharp",
      code: `public class OrderService
{
    private readonly IEmailSender _emailSender; // interface, Infrastructure'da implement edilir
}`,
    },
    solutionSteps: [
      "Somut sınıfın genel davranışını tanımlayan bir arayüz (ör. IEmailSender) oluşturun.",
      "Application katmanındaki bağımlılığı arayüze çevirin.",
      "Somut implementasyonu Infrastructure katmanında bırakıp DI container'da arayüze bağlayın.",
    ],
    verification:
      "Application katmanındaki projenin artık Infrastructure projesine bir ProjectReference'ı olmamalı (yalnızca arayüzler üzerinden konuşmalı).",
    impact: "Bir arayüz tanımlamak ve DI container'da kaydetmek gerekir; davranış değişmez.",
    rollback: "Arayüz, somut sınıfın mevcut sözleşmesini birebir yansıttığı sürece geri dönüş risksizdir.",
  },

  "QD-DOTNET-ARCH-004": {
    whatItMeans:
      "Domain (iş varlıkları/kuralları) katmanındaki bir sınıf, Entity Framework Core gibi bir ORM/Infrastructure paketine doğrudan referans veriyor.",
    whyItMatters:
      "Domain katmanı framework'ten bağımsız olması gereken en iç katmandır; bir ORM'e bağımlı olması Domain'i veritabanı teknolojisine kilitler ve bağımlılık yönünü tersine çevirir.",
    howDetected:
      "Analiz, Domain projesindeki bir sınıfın Entity Framework Core gibi bir ORM paketine (attribute veya tip referansı yoluyla) bağımlı olduğunu tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Veritabanı sağlayıcısı değiştirildiğinde veya EF Core majör sürüm yükseltmesi yapıldığında, Domain sınıfları da (olmaması gerekirken) etkilenir.",
    references: ["Clean Architecture — Dependency Rule"],
    riskFlow: {
      rootCause: "Domain sınıfı ORM attribute'u içeriyor",
      vulnerability: "En iç katman framework'e bağımlı hale geliyor",
      potentialConsequence: "ORM değişikliği Domain'i kırıyor",
      recommendedAction: "Mapping'i Infrastructure'a taşı",
    },
    badExample: {
      lang: "csharp",
      code: `public class Order
{
    [Column("order_date")] // EF Core attribute, Domain'de
    public DateTime OrderDate { get; set; }
}`,
    },
    goodExample: {
      lang: "csharp",
      code: `public class Order
{
    public DateTime OrderDate { get; set; } // POCO, mapping Infrastructure'da (Fluent API) yapılır
}`,
    },
    solutionSteps: [
      "Domain sınıfındaki EF Core attribute'larını (ör. [Column]) kaldırın.",
      "Aynı mapping'i Infrastructure katmanında Fluent API (OnModelCreating) ile tanımlayın.",
      "Domain projesinin EF Core paketine referansı olmadığını doğrulayın.",
    ],
    verification: "Domain projesinin .csproj dosyasında Microsoft.EntityFrameworkCore paket referansı bulunmamalı.",
    impact: "EF Core mapping'lerini Fluent API ile Infrastructure katmanına taşımak gerekir; veritabanı şeması aynı kalabilir.",
    rollback: "Mapping'ler birebir eşdeğer olduğu sürece migration gerekmeden geri alınabilir.",
  },

  "QD-DOTNET-ARCH-005": {
    whatItMeans:
      "İki proje birbirine referans veriyor — A, B'ye; B de A'ya bağımlı (dairesel/circular proje referansı).",
    whyItMatters:
      "Dairesel bağımlılıklar derleme sırasını belirsizleştirir ve genellikle bir sorumluluğun yanlış katmanda olduğuna işaret eder.",
    howDetected:
      "Proje referans grafiği analiz edilir; A projesi B'ye, B projesi de (doğrudan veya dolaylı olarak) A'ya referans veriyorsa dairesel bağımlılık tespit edilir.",
    realWorldImpact:
      "Dairesel referanslar bazı build sistemlerinde derleme hatasına yol açar veya hangi projenin 'önce' derlenmesi gerektiği belirsizleşir.",
    references: ["Acyclic Dependencies Principle (ADP)"],
    riskFlow: {
      rootCause: "İki proje birbirine referans veriyor",
      vulnerability: "Net bir katman sınırı yok",
      potentialConsequence: "Belirsiz derleme sırası / yapısal karmaşa",
      recommendedAction: "Paylaşılan tipleri ayrı projeye çıkar",
    },
    badExample: {
      lang: "text",
      code: `Qodrion.Api.csproj      -> ProjectReference: Qodrion.Worker.csproj
Qodrion.Worker.csproj   -> ProjectReference: Qodrion.Api.csproj`,
    },
    goodExample: {
      lang: "text",
      code: `Ortak tipler ayrı bir Qodrion.Contracts projesine taşınır;
hem Api hem Worker yalnızca Contracts'a referans verir.`,
    },
    solutionSteps: [
      "İki proje arasında paylaşılan tipleri (DTO, arayüz, enum) tespit edin.",
      "Bu paylaşılan tipleri yeni, bağımsız bir Contracts/Shared projesine taşıyın.",
      "Her iki projenin de yalnızca bu yeni projeye referans vermesini sağlayın, birbirlerine değil.",
    ],
    verification: "Proje referans grafiğinde A→B ve B→A yönünde bir döngü kalmamalı (ör. `dotnet list reference` ile kontrol edilebilir).",
    impact: "Paylaşılan tipleri ayrı bir projeye çıkarmak gerekir; bu orta ölçekli bir refactor olabilir.",
    rollback: "Yeni paylaşılan proje yalnızca taşınan tipleri içerdiği sürece geri dönülebilir, ama dairesel bağımlılığı geri getirir.",
  },

  "QD-DOTNET-SEC-001": {
    whatItMeans: "Kaynak kodda doğrudan bir API key, parola veya token sabit metin olarak yazılmış.",
    whyItMatters:
      "Kaynak kod bir repository'ye gönderilirse (veya zaten gönderilmişse) bu değer kalıcı olarak git geçmişinde kalır ve rotasyon/iptal gerektirir; CI/CD loglarına da sızabilir.",
    howDetected:
      "Gitleaks tabanlı secret scanner, kaynak kodda bilinen secret formatlarına (API key önekleri, yüksek entropili string atamaları vb.) uyan desenleri tarayarak bu bulguyu üretir; secret'ın kendisi hiçbir zaman Finding'e yazılmaz, yalnızca bir hash tutulur.",
    realWorldImpact:
      "GitGuardian'ın yıllık raporlarına göre halka açık GitHub repolarında her yıl milyonlarca secret tespit ediliyor; bir kez push edilen bir secret, repo private yapılsa bile git geçmişinde kalıcı olarak durur.",
    references: ["CWE-798: Use of Hard-coded Credentials"],
    riskFlow: {
      rootCause: "Secret kaynak koda sabit yazılmış",
      vulnerability: "Koda erişimi olan herkes secret'ı görebilir",
      potentialConsequence: "Secret çalınır, yetkisiz erişim/veri sızıntısı olur",
      recommendedAction: "Secret'ı taşı ve derhal rotate et",
    },
    badExample: { lang: "csharp", code: `var apiKey = "sk-live-51Hxxxxxxxxxxxxxxxx";` },
    goodExample: {
      lang: "csharp",
      code: `var apiKey = Environment.GetEnvironmentVariable("STRIPE_API_KEY")
    ?? throw new InvalidOperationException("STRIPE_API_KEY not set");`,
    },
    solutionSteps: [
      "Secret'ı koddan tamamen kaldırın.",
      "Değeri bir environment variable, User Secrets (local) veya bir secret manager'a (Azure Key Vault, AWS Secrets Manager) taşıyın.",
      "Sızan secret'ı DERHAL ilgili sağlayıcı panelinden iptal edip (rotate) yenisini üretin.",
      "Gelecekte tekrarını önlemek için CI pipeline'ına bir secret-scan adımı (bkz. QD-CICD-001) ekleyin.",
    ],
    verification:
      "Kod tabanında aynı secret deseni için tekrar tarama yapın (ör. yeni bir Qodrion taraması) ve bulgunun artık üretilmediğini doğrulayın; ayrıca eski secret'ın sağlayıcı tarafında devre dışı bırakıldığını teyit edin.",
    impact:
      "Secret'i bir environment variable/secret manager'a taşımak gerekir; ayrıca sızan değerin DERHAL rotate edilmesi (iptal edilip yenisinin üretilmesi) gerekir.",
    rollback: "Kod değişikliği kolayca geri alınabilir, ancak sızan secret'in rotate edilmesi geri alınamaz/zorunlu bir adımdır.",
  },

  "QD-DOTNET-SEC-002": {
    whatItMeans: "Dışarıdan erişilebilen bir API endpoint'inde `[Authorize]` (veya eşdeğeri) tanımlı değil.",
    whyItMatters: "Endpoint kimlik doğrulaması olmadan herkese açık kalır; bu veri sızıntısı veya yetkisiz işlem riskini doğurur.",
    howDetected:
      "Analiz, bir Controller/action'ın `[Authorize]` (veya denk bir yetkilendirme mekanizması) içermediğini ve `[AllowAnonymous]` ile de bilinçli olarak işaretlenmediğini tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "2019'daki First American Financial veri sızıntısında, yetkilendirme eksikliği olan bir endpoint üzerinden 885 milyon hassas belgeye kimlik doğrulaması olmadan erişilebiliyordu.",
    references: ["CWE-306: Missing Authentication for Critical Function", "OWASP Top 10 2021 — A01: Broken Access Control"],
    riskFlow: {
      rootCause: "Endpoint'te yetkilendirme attribute'u yok",
      vulnerability: "Herkes kimlik doğrulamadan erişebiliyor",
      potentialConsequence: "Yetkisiz veri erişimi/işlem",
      recommendedAction: "[Authorize] ekle veya bilinçli olarak AllowAnonymous işaretle",
    },
    badExample: { lang: "csharp", code: `[HttpGet("admin/users")]
public IActionResult GetUsers() => Ok(_userService.GetAll());` },
    goodExample: { lang: "csharp", code: `[Authorize(Roles = "Admin")]
[HttpGet("admin/users")]
public IActionResult GetUsers() => Ok(_userService.GetAll());` },
    solutionSteps: [
      "Endpoint'in gerçekten kimlik doğrulaması gerektirip gerektirmediğine karar verin.",
      "Gerekiyorsa `[Authorize]` (gerekirse Roles/Policy ile) ekleyin.",
      "Gerçekten public olması gerekiyorsa, bunu `[AllowAnonymous]` ile bilinçli olarak işaretleyin.",
      "Endpoint'i yetkisiz bir istemciyle test ederek 401/403 döndüğünü doğrulayın.",
    ],
    verification: "Endpoint'e token olmadan yapılan bir istek 401 Unauthorized (veya yetkisiz bir rolle 403 Forbidden) döndürmeli.",
    impact: "`[Authorize]` eklemek gerekir; endpoint gerçekten public olmalıysa bunun yerine bilinçli bir `[AllowAnonymous]` kullanılmalıdır.",
    rollback: "Attribute eklemek/çıkarmak tek satırlık, anında geri alınabilir bir değişikliktir.",
  },

  "QD-DOTNET-SEC-003": {
    whatItMeans:
      "CORS politikası, herhangi bir origin'den (`AllowAnyOrigin`) ve genellikle credential'larla birlikte istek kabul edecek şekilde yapılandırılmış.",
    whyItMatters:
      "Bu, herhangi bir web sitesinin kullanıcı adına kimlik bilgileriyle API'ye istek atabilmesine izin vererek CSRF benzeri saldırılara kapı açar.",
    howDetected:
      "Analiz, CORS policy tanımında `AllowAnyOrigin()` ile `AllowCredentials()`'ın birlikte (veya tek başına AllowAnyOrigin) kullanıldığını tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Aşırı izinli bir CORS politikası, kullanıcı tarayıcısında oturum açıkken ziyaret ettiği kötü niyetli bir sitenin, kullanıcı adına sessizce API'ye istek atabilmesine izin verebilir.",
    references: ["CWE-942: Permissive Cross-domain Policy with Untrusted Domains", "OWASP Top 10 2021 — A05: Security Misconfiguration"],
    riskFlow: {
      rootCause: "CORS politikası herhangi bir origin'e izin veriyor",
      vulnerability: "Kötü niyetli bir site kullanıcı adına istek atabilir",
      potentialConsequence: "CSRF benzeri yetkisiz işlem",
      recommendedAction: "Origin listesini daralt",
    },
    badExample: { lang: "csharp", code: `services.AddCors(o => o.AddDefaultPolicy(p =>
    p.AllowAnyOrigin().AllowAnyHeader().AllowCredentials()));` },
    goodExample: { lang: "csharp", code: `services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins("https://app.example.com").AllowCredentials()));` },
    solutionSteps: [
      "API'ye gerçekten erişmesi gereken origin'lerin (ör. frontend domain'leri) kesin listesini çıkarın.",
      "`AllowAnyOrigin()` yerine `WithOrigins(...)` ile bu listeyi tanımlayın.",
      "`AllowCredentials()` yalnızca gerçekten gerekiyorsa (ör. cookie tabanlı auth) kullanılmaya devam etsin.",
    ],
    verification: "Listede olmayan bir origin'den yapılan bir fetch isteği tarayıcı konsolunda CORS hatası vermeli.",
    impact: "İzin verilen origin listesini daraltmak; tüm gerçek origin'lerin listelendiğinden emin olunmalı, yoksa meşru istemciler engellenir.",
    rollback: "Origin listesi genişletilerek/daraltılarak kolayca ayarlanabilir, ancak production'da dar tutulması önerilir.",
  },

  "QD-DOTNET-SEC-004": {
    whatItMeans:
      "MD5 veya SHA1 gibi kriptografik olarak zayıf kabul edilen bir hash algoritması kullanılıyor (özellikle parola hash'leme için).",
    whyItMatters:
      "MD5/SHA1 hızlı hesaplanabilir olduğu için brute-force/rainbow table saldırılarına karşı yetersizdir; parola saklamada kullanılması ciddi bir risktir.",
    howDetected:
      "Analiz, kaynak kodda `MD5` veya `SHA1` sınıflarının (özellikle parola/hassas veri bağlamında) kullanıldığını tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "LinkedIn'in 2012 veri sızıntısında SHA1 ile (salt'sız) hash'lenmiş parolaların büyük bir kısmı, mevcut donanımla makul bir sürede kırılabildi.",
    references: [
      "CWE-327: Use of a Broken or Risky Cryptographic Algorithm",
      "CWE-916: Use of Password Hash With Insufficient Computational Effort",
      "OWASP Top 10 2021 — A02: Cryptographic Failures",
    ],
    riskFlow: {
      rootCause: "Zayıf hash algoritması (MD5/SHA1) kullanılıyor",
      vulnerability: "Hash hızlı hesaplanabildiği için brute-force'a açık",
      potentialConsequence: "Parolalar kırılır, hesaplar ele geçirilir",
      recommendedAction: "PBKDF2/BCrypt/Argon2'ye geç",
    },
    badExample: { lang: "csharp", code: `var hash = MD5.HashData(Encoding.UTF8.GetBytes(password));` },
    goodExample: {
      lang: "csharp",
      code: `var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);
// veya parola hash'leme için: BCrypt / Argon2`,
    },
    solutionSteps: [
      "Parola hash'leme için PBKDF2, BCrypt veya Argon2 gibi 'yavaş' ve salt'lı bir algoritmaya geçin.",
      "Genel bütünlük kontrolü (hash'leme parola DEĞİLSE) için en azından SHA256 kullanın.",
      "Mevcut kullanıcıların parolalarını, bir sonraki başarılı girişlerinde yeni algoritmayla yeniden hash'leyecek bir geçiş mekanizması ekleyin.",
    ],
    verification:
      "Yeni oluşturulan bir parola hash'inin uzunluğu/formatı artık MD5/SHA1 çıktısına değil, seçilen algoritmanın (ör. PBKDF2) formatına uymalı.",
    impact: "Mevcut hash'lenmiş parolaların yeniden hash'lenmesi (bir sonraki girişte) veya toplu migration gerekebilir.",
    rollback: "Hash algoritması değişikliği geriye dönük uyumlu değildir — eski hash'ler yeni algoritmayla doğrulanamaz, geçiş dikkatli planlanmalıdır.",
  },

  "QD-DOTNET-SEC-005": {
    whatItMeans: "SQL sorgusu, kullanıcı girdisi string birleştirme (`+` veya string interpolation) ile doğrudan sorgu metnine ekleniyor.",
    whyItMatters:
      "Bir saldırgan girdi alanına SQL kod parçası enjekte ederek veritabanını okuyabilir, değiştirebilir veya silebilir — OWASP Top 10'un en kritik maddelerinden biridir.",
    howDetected:
      "Analiz, bir SQL sorgu string'inin kullanıcı girdisiyle `+` birleştirme veya string interpolation yoluyla doğrudan oluşturulduğunu (parametreli sorgu kullanılmadığını) tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact: "2017 Equifax veri sızıntısı bir SQL injection zafiyeti üzerinden gerçekleşmiş ve 147 milyon kişinin kişisel verisi sızmıştı.",
    references: ["CWE-89: SQL Injection", "OWASP Top 10 2021 — A03: Injection"],
    riskFlow: {
      rootCause: "SQL sorgusu string birleştirmeyle oluşturuluyor",
      vulnerability: "Kullanıcı girdisi kod olarak yorumlanabiliyor",
      potentialConsequence: "Veritabanı okunur/değiştirilir/silinir",
      recommendedAction: "Parametreli sorguya geç",
    },
    badExample: { lang: "csharp", code: `var sql = $"SELECT * FROM Users WHERE Username = '{username}'";` },
    goodExample: {
      lang: "csharp",
      code: `var sql = "SELECT * FROM Users WHERE Username = @username";
command.Parameters.AddWithValue("@username", username);`,
    },
    solutionSteps: [
      "Dinamik string birleştirmeyi kaldırın.",
      "Parametreli sorgulara (`@parametre` + `Parameters.Add`) veya bir ORM'e (EF Core) geçin.",
      "Girdi doğrulamasını (ör. beklenen format/uzunluk) ek bir savunma katmanı olarak koruyun.",
    ],
    verification: "Girdi alanına `' OR '1'='1` gibi klasik bir injection payload'ı girildiğinde sorgu davranışı değişmemeli (ör. tüm kayıtlar dönmemeli).",
    impact: "Parametreli sorgulara (veya bir ORM'e) geçmek; davranış aynı kalır, yalnızca girdi artık kod olarak yorumlanmaz.",
    rollback: "Parametreli sorgu birebir aynı sonucu döndürdüğü sürece risksiz bir değişikliktir.",
  },

  "QD-DOTNET-CONFIG-001": {
    whatItMeans: "Veritabanı bağlantı dizesi (kullanıcı adı/parola dahil) appsettings.json veya web.config içinde düz metin olarak duruyor.",
    whyItMatters:
      "Bu dosya repository'ye commit edilirse veritabanı kimlik bilgileri kalıcı olarak sızar; ayrıca config dosyasına erişimi olan herkes parolayı görebilir.",
    howDetected:
      "Analiz, appsettings.json/web.config içindeki bir connection string değerinde `Password=`/`Pwd=` gibi bir desenin düz metin olarak göründüğünü tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Bir config dosyası yanlışlıkla public bir repoya commit edilirse, veritabanına doğrudan internet üzerinden erişim bilgileri (eğer veritabanı dışarıdan erişilebilirse) ifşa olur.",
    references: ["CWE-798: Use of Hard-coded Credentials", "OWASP Top 10 2021 — A02: Cryptographic Failures"],
    riskFlow: {
      rootCause: "Connection string'de parola düz metin",
      vulnerability: "Config dosyasına erişen herkes parolayı görebilir",
      potentialConsequence: "Veritabanına yetkisiz erişim",
      recommendedAction: "Parolayı secret kaynağına taşı",
    },
    badExample: { lang: "json", code: `"ConnectionStrings": { "Default": "Server=db;User Id=sa;Password=P@ssw0rd123;" }` },
    goodExample: { lang: "json", code: `"ConnectionStrings": { "Default": "Server=db;User Id=sa;" }
// Password, User Secrets/Key Vault/env variable'dan okunur` },
    solutionSteps: [
      "Parolayı connection string'den çıkarın.",
      "Local geliştirme için .NET User Secrets, production için bir secret manager/environment variable kullanın.",
      "Mevcut parolayı rotate edin (özellikle değer daha önce bir repoya commit edilmişse).",
    ],
    verification: "appsettings.json dosyasında (production/paylaşılan dosyalarda) artık açık bir parola değeri görünmemeli.",
    impact: "Parolayı bir secret manager'a taşımak; bağlantı dizesi formatı değişmez, yalnızca kaynağı değişir.",
    rollback: "Secret kaynağı geri alınabilir ama repoya girmiş eski parolanın rotate edilmesi gerekir.",
  },

  "QD-DOTNET-CONFIG-002": {
    whatItMeans:
      "Production'a gidebilecek bir config dosyasında debug modu açık veya detaylı hata sayfaları (stack trace dahil) etkin bırakılmış.",
    whyItMatters:
      "Bu bayraklar açıkken oluşan bir hata, dosya yolları/sürüm bilgisi/stack trace gibi iç mimariyi ifşa eden detayları doğrudan kullanıcıya gösterir.",
    howDetected:
      "Analiz, bir config dosyasında `debug=\"true\"` veya `customErrors mode=\"Off\"` gibi production için riskli bayrakları tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Debug modunda oluşan bir hata, veritabanı sunucu adı, dosya yolları ve bazen SQL sorgusunun kendisini içeren tam bir stack trace'i doğrudan tarayıcıda gösterebilir.",
    references: ["CWE-489: Active Debug Code", "OWASP Top 10 2021 — A05: Security Misconfiguration"],
    riskFlow: {
      rootCause: "Debug/detaylı hata modu açık bırakılmış",
      vulnerability: "Hata anında iç mimari detayları sızıyor",
      potentialConsequence: "Saldırgan sistem hakkında bilgi toplar",
      recommendedAction: "Production'da debug/customErrors'ı kapat",
    },
    badExample: { lang: "xml", code: `<compilation debug="true" />
<customErrors mode="Off" />` },
    goodExample: { lang: "xml", code: `<compilation debug="false" />
<customErrors mode="RemoteOnly" />` },
    solutionSteps: [
      "Production config'inde (ör. appsettings.Production.json/Web.Release.config) debug'ı false yapın.",
      "customErrors'ı `RemoteOnly` veya `On` olarak ayarlayın.",
      "Kullanıcıya gösterilecek genel bir hata sayfası tanımlayın; detaylı hatalar yalnızca sunucu loglarına yazılsın.",
    ],
    verification: "Production ortamında kasıtlı olarak tetiklenen bir hata, kullanıcıya stack trace değil genel bir hata sayfası göstermeli.",
    impact: "Bayrakları production profili için kapatmak; local geliştirme ortamında debug açık kalabilir (environment-specific config ile).",
    rollback: "Tek satırlık config değişikliği, anında geri alınabilir.",
  },

  "QD-DOTNET-CONFIG-003": {
    whatItMeans: "API key, SMTP parolası gibi hassas bir değer bir config dosyasına açık değer olarak yazılmış.",
    whyItMatters: "Config dosyaları genellikle kod ile aynı repoya commit edilir; bu da secret'i kalıcı olarak sızdırır.",
    howDetected:
      "Analiz, bir config anahtarının (ör. Smtp:Password, ApiKey) değerinin boş olmayan, görünür bir secret deseniyle eşleştiğini tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "SEC-001'e benzer şekilde, bu secret bir repoya commit edilirse kalıcı olarak sızar; config dosyaları genellikle kod incelemesinde SEC-001'den daha az dikkat çeker.",
    references: ["CWE-798: Use of Hard-coded Credentials", "CWE-256: Plaintext Storage of a Password"],
    riskFlow: {
      rootCause: "Hassas değer config dosyasına açık yazılmış",
      vulnerability: "Config dosyasına erişen herkes değeri görebilir",
      potentialConsequence: "Secret sızıntısı",
      recommendedAction: "Değeri secret kaynağına taşı",
    },
    badExample: { lang: "json", code: `"Smtp": { "Password": "MySmtpPass!23" }` },
    goodExample: { lang: "json", code: `"Smtp": { "Password": "" } // değer User Secrets/Key Vault/env variable'dan inject edilir` },
    solutionSteps: [
      "Değeri config dosyasından silin (boş string veya anahtar kaldırılmış olarak bırakın).",
      "Gerçek değeri User Secrets/Key Vault/environment variable'dan sağlayın.",
      "Sızan değeri rotate edin.",
    ],
    verification: "Config dosyasındaki ilgili anahtarın değeri boş olmalı; gerçek değer yalnızca deploy zamanında inject edilmeli.",
    impact: "Değeri bir secret kaynağına taşımak; config şeması (anahtar adı) aynı kalabilir.",
    rollback: "Sızan değerin rotate edilmesi gerektiği için kod değişikliği geri alınsa bile secret rotasyonu kalıcıdır.",
  },

  "QD-DOTNET-DEP-001": {
    whatItMeans: "Projede kullanılan bir NuGet paketinin güncel bir sürümü mevcut ama proje eski bir sürüme sabitlenmiş.",
    whyItMatters:
      "Eski paketler bilinen hata düzeltmelerini, performans iyileştirmelerini ve bazen güvenlik yamalarını içermeyebilir; zamanla büyük bir sürüm farkı birikir.",
    howDetected:
      "Analiz, projede referans verilen bir NuGet paketinin sürümünü NuGet.org'daki (veya yapılandırılmış feed'deki) en güncel kararlı sürümle karşılaştırarak önemli bir fark tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact: "Eski bir paket sürümünde düzeltilmiş bir performans sorunu veya davranış hatası, güncel sürüme geçene kadar projede yaşamaya devam eder.",
    references: ["CWE-1104: Use of Unmaintained Third Party Components"],
    riskFlow: {
      rootCause: "Paket sürümü güncel değil",
      vulnerability: "Bilinen hata düzeltmelerinden/iyileştirmelerden yararlanılamıyor",
      potentialConsequence: "Teknik borç birikimi",
      recommendedAction: "Güncel kararlı sürüme yükselt",
    },
    badExample: { lang: "xml", code: `<PackageReference Include="Newtonsoft.Json" Version="9.0.1" />` },
    goodExample: { lang: "xml", code: `<PackageReference Include="Newtonsoft.Json" Version="13.0.3" />` },
    solutionSteps: [
      "Paketin changelog/release notes'unu inceleyerek breaking change olup olmadığını kontrol edin.",
      "`dotnet add package <isim> --version <yeni-sürüm>` ile güncelleyin.",
      "Build ve test suite'inin güncellemeden sonra da geçtiğini doğrulayın.",
    ],
    verification: "`dotnet list package --outdated` komutu bu paket için artık bir güncelleme önermemeli.",
    impact: "Sürüm yükseltmesi paketin breaking change'lerine bağlı olarak küçük kod düzenlemeleri gerektirebilir; yükseltmeden önce changelog incelenmelidir.",
    rollback: "`PackageReference` sürümünü eski değerine döndürmek anlık geri alınabilir bir işlemdir.",
  },

  "QD-DOTNET-DEP-002": {
    whatItMeans: "Kullanılan bir paket sürümünde bilinen (CVE'li) bir güvenlik açığı var.",
    whyItMatters: "Bu açık uygulamanın saldırı yüzeyinin doğrudan bir parçası haline gelir; genellikle istismar kodu (exploit) kamuya açıktır.",
    howDetected:
      "Analiz, proje bağımlılıklarını bilinen bir güvenlik açığı veritabanıyla (NuGet'in resmi advisory kaynağı) karşılaştırarak eşleşen bir CVE/GHSA tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Log4Shell gibi olaylar, yaygın kullanılan bir kütüphanedeki tek bir bilinen zafiyetin binlerce uygulamayı aynı anda risk altına sokabileceğini gösterdi.",
    references: ["OWASP Top 10 2021 — A06: Vulnerable and Outdated Components"],
    riskFlow: {
      rootCause: "Kullanılan paket sürümünde bilinen CVE var",
      vulnerability: "Saldırı yüzeyi genişliyor, exploit kamuya açık olabilir",
      potentialConsequence: "Uygulama bu zafiyet üzerinden istismar edilir",
      recommendedAction: "Yamalı sürüme yükselt",
    },
    badExample: { lang: "xml", code: `<PackageReference Include="System.Text.Encodings.Web" Version="4.5.0" /> <!-- bilinen CVE -->` },
    goodExample: { lang: "xml", code: `<PackageReference Include="System.Text.Encodings.Web" Version="4.5.1" /> <!-- yama içeren sürüm -->` },
    solutionSteps: [
      "`dotnet list package --vulnerable` ile tam zafiyet detayını (CVE/GHSA linki) inceleyin.",
      "Yama içeren en düşük sürüme yükseltin (gereksiz yere en güncel sürüme atlamak yerine).",
      "Yama yoksa, zafiyetli API'yi kullanmayı geçici olarak durdurun veya alternatif bir pakete geçin.",
    ],
    verification: "`dotnet list package --vulnerable` komutu bu paket için artık bir zafiyet raporlamamalı.",
    impact: "Yamalı sürüme yükseltmek genellikle düşük risklidir (güvenlik yaması çoğunlukla API uyumludur) ama yine de test edilmelidir.",
    rollback: "Sürüm geri alınabilir ama bu bilinen açığı yeniden açar — yalnızca acil bir regresyon durumunda geçici olarak yapılmalıdır.",
  },

  "QD-DOTNET-DEP-003": {
    whatItMeans:
      "DEP-002'ye benzer, ama bu bulgu statik bir liste yerine OSV.dev'in canlı veritabanına yapılan gerçek zamanlı bir sorgudan geliyor.",
    whyItMatters:
      "Zafiyet veritabanları sürekli güncellendiği için, dün 'temiz' görünen bir paket bugün bilinen bir CVE ile eşleşebilir; bu bulgu güncelliğini korur.",
    howDetected:
      "Qodrion, tarama anında OSV.dev'in canlı API'sine bağımlılık listesini sorgular; dönen sonuçta bir eşleşme varsa bu bulgu üretilir.",
    realWorldImpact: "Bir paket bugün temiz görünse bile, yarın yeni bir CVE yayınlanabilir — periyodik yeniden tarama bu tür yeni açıkları hızlıca yakalar.",
    references: ["OWASP Top 10 2021 — A06: Vulnerable and Outdated Components"],
    riskFlow: {
      rootCause: "OSV.dev canlı verisinde bilinen bir zafiyet eşleşmesi var",
      vulnerability: "Güncel, aktif bir zafiyet veritabanı eşleşmesi",
      potentialConsequence: "Bilinen bir açık üzerinden istismar riski",
      recommendedAction: "Önerilen yamalı sürüme yükselt",
    },
    badExample: { lang: "xml", code: `<PackageReference Include="SomePackage" Version="2.1.0" /> <!-- OSV.dev: GHSA-xxxx -->` },
    goodExample: { lang: "xml", code: `<PackageReference Include="SomePackage" Version="2.1.4" /> <!-- GHSA-xxxx yamalı -->` },
    solutionSteps: [
      "OSV.dev'in bulgu detayındaki GHSA/CVE linkini açıp etkilenen sürüm aralığını inceleyin.",
      "Önerilen yamalı sürüme yükseltin.",
      "Yama yoksa alternatif bir pakete geçmeyi değerlendirin.",
    ],
    verification: "Projeyi yeniden tarattığınızda aynı OSV.dev eşleşmesi tekrar görünmemeli.",
    impact: "OSV.dev'in önerdiği yamalı sürüme yükseltmek; doğrudan bir yama sürümü yoksa alternatif pakete geçiş gerekebilir.",
    rollback: "Sürüm yükseltmesi geri alınabilir ama zafiyeti yeniden açar.",
  },

  "QD-LEGACY-EOL-001": {
    whatItMeans:
      "Proje, Microsoft'un artık güvenlik yaması yayınlamadığı (End-of-Life) bir .NET sürümünü (ör. .NET Framework 4.5, .NET Core 2.1) hedefliyor.",
    whyItMatters: "EOL bir framework'te bulunacak yeni güvenlik açıkları asla yamanmayacaktır; bu, zamanla kritik, düzeltilemeyen bir risk biriktirir.",
    howDetected:
      "Proje dosyasındaki (.csproj) TargetFramework değeri, Microsoft'un resmi .NET destek takvimine göre artık güvenlik yaması almayan bir sürümle eşleştiğinde bu bulgu üretilir.",
    realWorldImpact:
      ".NET Framework 4.5 gibi EOL bir sürümde gelecekte bulunacak bir güvenlik açığı (ör. bir serileştirme zafiyeti) hiçbir zaman resmi bir yama almayacaktır — bu, projeyi süresiz olarak açık bırakır.",
    references: ["Microsoft .NET ve .NET Framework Destek Yaşam Döngüsü Politikası"],
    riskFlow: {
      rootCause: "Proje EOL bir .NET sürümünü hedefliyor",
      vulnerability: "Yeni güvenlik açıkları asla yamanmayacak",
      potentialConsequence: "Düzeltilemeyen, kalıcı bir risk birikir",
      recommendedAction: "Güncel bir LTS sürümüne yükselt",
    },
    badExample: { lang: "xml", code: `<TargetFramework>net45</TargetFramework>` },
    goodExample: { lang: "xml", code: `<TargetFramework>net10.0</TargetFramework>` },
    solutionSteps: [
      "Mevcut .NET sürümü ile hedef LTS sürüm (ör. net10.0) arasındaki breaking change'leri (Microsoft'un resmi migration kılavuzuyla) inceleyin.",
      "Projeyi önce bir ara LTS sürümüne, gerekiyorsa kademeli olarak hedef sürüme taşıyın.",
      "Üçüncü parti paketlerin hedef sürümle uyumlu olduğunu doğrulayın.",
      "Modernization Roadmap özelliğini kullanarak önceliklendirilmiş bir plan oluşturun.",
    ],
    verification: ".csproj dosyasındaki TargetFramework, Microsoft'un destek takviminde 'Active Support' veya 'LTS' durumunda bir sürüme işaret etmeli.",
    impact:
      "Framework yükseltmesi genellikle en büyük modernizasyon efor kalemidir; API uyumsuzlukları, üçüncü parti paket uyumluluğu gibi konular detaylı planlama gerektirir.",
    rollback: "Büyük bir framework downgrade'i genellikle pratik değildir; yükseltme öncesi staging/test ortamında kapsamlı doğrulama önerilir.",
  },

  "QD-LEGACY-EOL-002": {
    whatItMeans:
      "Proje, henüz EOL olmamış ama Microsoft'un destek takviminde önümüzdeki 12 ay içinde desteği bitecek bir .NET sürümünü hedefliyor.",
    whyItMatters: "EOL-001'in erken uyarı versiyonudur — şimdi planlanırsa yükseltme acil bir kriz yerine kontrollü bir iş haline gelir.",
    howDetected:
      "TargetFramework değeri, Microsoft'un destek takviminde önümüzdeki 12 ay içinde desteği sona erecek bir sürümle eşleştiğinde bu bulgu üretilir.",
    realWorldImpact: "Yükseltme planlanmazsa, destek bitiş tarihine yaklaşıldığında EOL-001'in acil/kritik versiyonuna dönüşür.",
    references: ["Microsoft .NET Destek Yaşam Döngüsü Politikası"],
    riskFlow: {
      rootCause: "Hedeflenen sürümün desteği yakında bitiyor",
      vulnerability: "Planlama yapılmazsa EOL riski yaklaşıyor",
      potentialConsequence: "Acil, baskı altında bir yükseltme ihtiyacı",
      recommendedAction: "Yükseltmeyi şimdiden planla",
    },
    badExample: { lang: "xml", code: `<TargetFramework>net8.0</TargetFramework> <!-- destek tarihi yaklaşıyor -->` },
    goodExample: { lang: "xml", code: `<TargetFramework>net10.0</TargetFramework> <!-- güncel LTS -->` },
    solutionSteps: [
      "Microsoft'un destek takviminden kesin bitiş tarihini not edin.",
      "Bir sonraki LTS sürümüne geçiş için bir zaman çizelgesi planlayın.",
      "Yükseltmeyi bitiş tarihinden önce tamamlayacak şekilde sprint'lere dağıtın.",
    ],
    verification: "TargetFramework, destek bitiş tarihine en az birkaç ay kala güncel bir LTS sürümüne taşınmış olmalı.",
    impact: "EOL-001'e göre daha küçük bir adımdır; yine de bağımlılıkların uyumluluğu kontrol edilmelidir.",
    rollback: "Sürüm hedefi geri alınabilir ama desteğin bitmesine daha az zaman bırakır.",
  },

  "QD-LEGACY-DEP-001": {
    whatItMeans: "Proje, modern `PackageReference` formatı yerine eski `packages.config` ile NuGet paketlerini yönetiyor.",
    whyItMatters:
      "`packages.config` transitive bağımlılık yönetimi, merkezi sürüm yönetimi gibi modern NuGet özelliklerini desteklemez ve SDK-style proje formatına geçişin önünde bir engeldir.",
    howDetected:
      "Proje klasöründe bir `packages.config` dosyasının varlığı (ve .csproj'un SDK-style PackageReference kullanmadığı) tespit edildiğinde bu bulgu üretilir.",
    realWorldImpact:
      "packages.config kullanan bir proje, modern `dotnet` CLI komutlarının bazılarıyla tam uyumlu çalışmayabilir ve merkezi paket sürüm yönetimi (Directory.Packages.props) kullanılamaz.",
    references: ["NuGet — Migrate from packages.config to PackageReference"],
    riskFlow: {
      rootCause: "Proje eski packages.config formatını kullanıyor",
      vulnerability: "Modern NuGet özellikleri kullanılamıyor",
      potentialConsequence: "SDK-style formata geçiş engelleniyor",
      recommendedAction: "PackageReference formatına migrate et",
    },
    badExample: { lang: "xml", code: `<!-- packages.config -->
<package id="Newtonsoft.Json" version="9.0.1" targetFramework="net45" />` },
    goodExample: { lang: "xml", code: `<!-- .csproj içinde -->
<PackageReference Include="Newtonsoft.Json" Version="13.0.3" />` },
    solutionSteps: [
      "Visual Studio'nun 'Migrate packages.config to PackageReference' aracını kullanın (sağ tık → proje).",
      "Migration sonrası .csproj dosyasını SDK-style formata (gerekirse) dönüştürün.",
      "Projeyi yeniden derleyip tüm paket referanslarının doğru çözüldüğünü doğrulayın.",
    ],
    verification: "Proje klasöründe artık bir packages.config dosyası olmamalı; tüm paketler .csproj içinde PackageReference olarak görünmeli.",
    impact: "Visual Studio'nun 'Migrate to PackageReference' aracı veya manuel dönüşüm; genellikle düşük-orta risklidir.",
    rollback: "`packages.config`'e dönmek mümkündür ama modernizasyonun önünü tekrar tıkar.",
  },

  "QD-LEGACY-PATTERN-001": {
    whatItMeans: "Proje, Microsoft'un .NET Framework'e özgü eski bir servis teknolojisi olan WCF (Windows Communication Foundation) kullanıyor.",
    whyItMatters:
      "WCF modern .NET (Core/5+) tarafından resmi olarak desteklenmez; bu, projenin .NET Framework'e kilitlenmesine neden olan en güçlü 'migration blocker'lardan biridir.",
    howDetected:
      "Analiz, kaynak kodda `[ServiceContract]`/`[OperationContract]` gibi WCF'ye özgü attribute'ları veya bir WCF servis host yapılandırması tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Bir ekip .NET Framework'ten .NET'e geçmeye karar verdiğinde, WCF servisleri genellikle projenin modernizasyonunu durduran tek engel haline gelir çünkü doğrudan bir 1:1 karşılığı yoktur.",
    references: ["Microsoft — .NET Modernization Guidance (WCF alternatifleri)"],
    riskFlow: {
      rootCause: "Proje WCF kullanıyor",
      vulnerability: "WCF modern .NET'te desteklenmiyor",
      potentialConsequence: ".NET Framework'e kalıcı kilitlenme",
      recommendedAction: "Kademeli olarak gRPC/REST'e geç",
    },
    badExample: { lang: "csharp", code: `[ServiceContract]
public interface IOrderService
{
    [OperationContract] Order GetOrder(int id);
}` },
    goodExample: { lang: "csharp", code: `// gRPC veya ASP.NET Core Minimal API ile modern bir servis sözleşmesi
app.MapGet("/orders/{id}", (int id, IOrderService svc) => svc.GetOrder(id));` },
    solutionSteps: [
      "WCF servisinin gerçek sözleşmesini (metodlar, veri tipleri) dokümante edin.",
      "Hedef teknolojiye (gRPC, ASP.NET Core Web API) karşılık gelen bir servis iskeleti oluşturun.",
      "İstemcileri kademeli olarak yeni servise yönlendirin (strangler fig deseni).",
      "Tüm trafik taşındıktan sonra eski WCF servisini kaldırın.",
    ],
    verification: "Yeni servis, eski WCF servisinin tüm operasyonlarını karşılıyor olmalı ve istemciler yeni servise başarıyla bağlanabilmeli.",
    impact: "WCF'den gRPC/REST'e geçiş büyük bir efor gerektirir; genellikle kademeli bir 'strangler fig' yaklaşımıyla yapılır.",
    rollback: "Her iki servis bir süre paralel çalıştırılabilir, bu da geri dönüşü güvenli hale getirir.",
  },

  "QD-LEGACY-PATTERN-002": {
    whatItMeans: "Proje, ASP.NET Web Forms (.aspx/.aspx.cs code-behind) ile sayfalar içeriyor.",
    whyItMatters:
      "Web Forms modern .NET'te hiç desteklenmez; ViewState, server control gibi temel kavramların modern web mimarisinde karşılığı yoktur — bu en yüksek maliyetli modernizasyon blocker'ıdır.",
    howDetected: "Analiz, proje içinde `.aspx`/`.aspx.cs` code-behind dosya çiftlerini tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "WebForms'un ViewState ve server control modeli modern .NET'te hiç yoktur; bu nedenle WebForms içeren projeler genellikle 'yükseltilemez, yalnızca yeniden yazılabilir' olarak sınıflandırılır.",
    references: ["Microsoft — .NET Modernization Guidance (WebForms alternatifleri)"],
    riskFlow: {
      rootCause: "Proje WebForms (.aspx) kullanıyor",
      vulnerability: "WebForms modern .NET'te hiç desteklenmiyor",
      potentialConsequence: "En yüksek maliyetli modernizasyon engeli",
      recommendedAction: "Kademeli olarak Razor Pages/Blazor'a yeniden yaz",
    },
    badExample: { lang: "aspx", code: `<!-- Default.aspx -->
<asp:GridView ID="GridView1" runat="server" />` },
    goodExample: { lang: "csharp", code: `// Razor Pages veya Blazor/React tabanlı bir sayfa
@page
public class OrdersModel : PageModel { public List<Order> Orders { get; set; } }` },
    solutionSteps: [
      "Sayfa sayfa, hangi WebForms sayfalarının hâlâ aktif kullanıldığını envanterleyin.",
      "En kritik/yoğun kullanılan sayfalardan başlayarak Razor Pages veya Blazor'a yeniden yazın.",
      "Yeni ve eski sayfaları bir süre yan yana (reverse proxy ile) çalıştırın.",
      "Tüm trafik taşındıktan sonra eski WebForms uygulamasını kaldırın.",
    ],
    verification: "Taşınan her sayfa için, eski WebForms sayfasıyla aynı iş akışının yeni sayfada da çalıştığı manuel/otomatik olarak doğrulanmalı.",
    impact: "Tam bir yeniden yazım gerektirir; genellikle projenin en büyük modernizasyon kalemidir ve ayrı bir yol haritasıyla ele alınmalıdır.",
    rollback: "Pratik değildir — bu tür bir geçiş genellikle tek yönlü bir projedir.",
  },

  "QD-DOCKER-SEC-001": {
    whatItMeans: "Dockerfile'ın son (runtime) stage'inde bir `USER` direktifi yok, bu da container'ın varsayılan olarak root kullanıcısıyla çalışacağı anlamına gelir.",
    whyItMatters:
      "Container içinde bir güvenlik açığı istismar edilirse, root olarak çalışmak saldırganın container'dan host'a (container escape) veya container içinde daha fazla zarar vermesini kolaylaştırır.",
    howDetected: "Analiz, Dockerfile'ın son (runtime) stage'inde bir `USER` direktifi bulunmadığını tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "CVE-2019-5736 (runc container escape) gibi zafiyetlerde, root olarak çalışan container'lar host sistemine erişim için daha geniş bir saldırı yüzeyi sunuyordu.",
    references: ["CWE-250: Execution with Unnecessary Privileges", "CIS Docker Benchmark"],
    riskFlow: {
      rootCause: "Dockerfile'da USER direktifi yok",
      vulnerability: "Container root olarak çalışıyor",
      potentialConsequence: "Container escape durumunda daha büyük hasar",
      recommendedAction: "Non-root USER direktifi ekle",
    },
    badExample: { lang: "dockerfile", code: `FROM mcr.microsoft.com/dotnet/aspnet:10.0
COPY . .
ENTRYPOINT ["dotnet", "App.dll"]` },
    goodExample: { lang: "dockerfile", code: `FROM mcr.microsoft.com/dotnet/aspnet:10.0
COPY . .
USER app
ENTRYPOINT ["dotnet", "App.dll"]` },
    solutionSteps: [
      "Dockerfile'da bir non-root kullanıcı oluşturun (resmi .NET image'ları genelde hazır bir 'app' kullanıcısı sağlar).",
      "`USER app` direktifini ENTRYPOINT'ten önce ekleyin.",
      "Uygulamanın ihtiyaç duyduğu dosya/dizin izinlerinin bu kullanıcıya verildiğinden emin olun.",
    ],
    verification: "`docker exec <container> whoami` komutu root değil, tanımlanan non-root kullanıcıyı döndürmeli.",
    impact: "`USER` eklemek genellikle düşük risklidir; uygulamanın root'a özel bir dosya/port'a ihtiyacı varsa ek izin ayarlaması gerekebilir.",
    rollback: "Direktifi kaldırmak anlık geri alınabilir bir değişikliktir.",
  },

  "QD-DOCKER-SEC-002": {
    whatItMeans: "Dockerfile, container'ın canlı/sağlıklı olup olmadığını kontrol eden bir `HEALTHCHECK` direktifi içermiyor.",
    whyItMatters:
      "HEALTHCHECK olmadan orkestratör (Docker/Kubernetes), process çalışıyor olsa bile uygulamanın gerçekten istek karşılayıp karşılamadığını bilemez — 'zombi' bir container trafik almaya devam edebilir.",
    howDetected: "Analiz, Dockerfile'ın son stage'inde bir `HEALTHCHECK` direktifi bulunmadığını tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact: "Askıda kalmış (hung) ama hâlâ çalışıyor görünen bir container, HEALTHCHECK olmadan orkestratör tarafından fark edilmeden trafik almaya devam edebilir.",
    references: ["Docker — Dockerfile reference (HEALTHCHECK)", "CIS Docker Benchmark"],
    riskFlow: {
      rootCause: "Dockerfile'da HEALTHCHECK direktifi yok",
      vulnerability: "Orkestratör gerçek sağlık durumunu bilmiyor",
      potentialConsequence: "Askıda kalmış container trafik almaya devam ediyor",
      recommendedAction: "HEALTHCHECK direktifi ekle",
    },
    badExample: { lang: "dockerfile", code: `FROM mcr.microsoft.com/dotnet/aspnet:10.0
ENTRYPOINT ["dotnet", "App.dll"]` },
    goodExample: { lang: "dockerfile", code: `FROM mcr.microsoft.com/dotnet/aspnet:10.0
HEALTHCHECK --interval=30s --timeout=3s CMD curl -f http://localhost:8080/health || exit 1
ENTRYPOINT ["dotnet", "App.dll"]` },
    solutionSteps: [
      "Uygulamaya basit bir `/health` endpoint'i ekleyin (henüz yoksa).",
      "Dockerfile'a uygun bir interval/timeout ile `HEALTHCHECK` direktifi ekleyin.",
      "Orkestratörün (Docker Compose/Kubernetes) bu health check sonucuna göre yeniden başlatma yapacak şekilde yapılandırıldığını doğrulayın.",
    ],
    verification: "`docker ps` çıktısında container'ın durumu 'healthy' olarak görünmeli (birkaç health check döngüsünden sonra).",
    impact: "Uygulamaya bir `/health` endpoint'i eklemek gerekebilir; orkestratör bu sinyali kullanarak sağlıksız container'ları yeniden başlatabilir.",
    rollback: "Direktif kaldırılarak anlık geri alınabilir.",
  },

  "QD-DOCKER-SEC-003": {
    whatItMeans: "Dockerfile, `latest` etiketi gibi sabitlenmemiş veya güvenilirliği doğrulanmamış bir base image kullanıyor.",
    whyItMatters:
      "`latest` zaman içinde farklı bir image'a işaret edebilir (reproducibility kaybı) ve güvenilmeyen bir kaynaktan gelen image içine gömülü zararlı yazılım taşıyabilir.",
    howDetected: "Analiz, FROM direktifinde `:latest` etiketinin veya bir etiketin hiç belirtilmediğini (ki bu da latest'e eşdeğerdir) tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact: "`:latest` etiketine sahip bir image zamanla farklı bir imaja işaret edebilir; bu, 'dün çalışıyordu, bugün çalışmıyor' tarzı sorunlara yol açabilir.",
    references: ["CIS Docker Benchmark", "CWE-1104: Use of Unmaintained Third Party Components"],
    riskFlow: {
      rootCause: "Base image sabitlenmemiş (latest)",
      vulnerability: "Build tekrarlanabilir değil, kaynak doğrulanmamış olabilir",
      potentialConsequence: "Beklenmedik değişiklik veya zararlı image",
      recommendedAction: "Sabit sürüm/digest'e sabitle",
    },
    badExample: { lang: "dockerfile", code: `FROM myregistry/base:latest` },
    goodExample: { lang: "dockerfile", code: `FROM mcr.microsoft.com/dotnet/aspnet:10.0.1@sha256:abcdef...` },
    solutionSteps: [
      "Base image için belirli bir sürüm etiketi (ör. `10.0.1`) veya tercihen bir digest (`@sha256:...`) kullanın.",
      "Base image'ı periyodik olarak güncellemek için bir süreç (ör. Dependabot/Renovate) kurun.",
      "Yeni sürüme geçmeden önce image'ın güvenilir bir kaynaktan (ör. mcr.microsoft.com) geldiğini doğrulayın.",
    ],
    verification: "Dockerfile'daki FROM satırı artık `:latest` içermemeli, sabit bir sürüm/digest içermeli.",
    impact: "Sabit bir sürüm/digest'e geçmek build tekrarlanabilirliğini artırır; periyodik güncelleme için bir süreç (ör. Dependabot) kurulmalıdır.",
    rollback: "Base image referansı kolayca eski değerine döndürülebilir.",
  },

  "QD-CICD-001": {
    whatItMeans: "CI/CD pipeline tanımında, commit edilen kodda secret taraması yapan bir adım (ör. Gitleaks, TruffleHog) bulunmuyor.",
    whyItMatters: "Bu kontrol olmadan, bir geliştirici yanlışlıkla bir secret commit ederse bu merge edilene kadar fark edilmeyebilir.",
    howDetected: "Analiz, CI pipeline tanımında (GitHub Actions/Azure Pipelines YAML) bilinen bir secret-scan aracına referans bulamadığında bu bulguyu üretir.",
    realWorldImpact: "Bu kontrol olmadan sızan bir secret, merge edilip (ve git geçmişinde kalıcı hale gelip) fark edilmeyebilir.",
    references: ["OWASP DevSecOps Guideline"],
    riskFlow: {
      rootCause: "CI'da secret-scan adımı yok",
      vulnerability: "Yanlışlıkla commit edilen secret fark edilmiyor",
      potentialConsequence: "Secret sızıntısı merge sonrası fark ediliyor",
      recommendedAction: "Pipeline'a secret-scan adımı ekle",
    },
    badExample: { lang: "yaml", code: `jobs:
  build:
    steps:
      - run: dotnet build` },
    goodExample: { lang: "yaml", code: `jobs:
  build:
    steps:
      - uses: gitleaks/gitleaks-action@v2
      - run: dotnet build` },
    solutionSteps: [
      "Pipeline'a bir secret-scan adımı (ör. `gitleaks/gitleaks-action`) ekleyin.",
      "Taramayı her pull request'te çalışacak şekilde yapılandırın.",
      "Bulunan bir secret varsa, merge'ü engelleyip secret'ı derhal rotate edin.",
    ],
    verification:
      "Pipeline tanımında artık bir secret-scan adımı bulunmalı ve bir test PR'ında (kasıtlı sahte bir secret ile) bu adımın gerçekten çalışıp build'i kırdığı doğrulanmalı.",
    impact: "Pipeline'a bir adım eklemek düşük risklidir; geçmişte kalmış secret'ler tespit edilirse bunların da rotate edilmesi gerekir.",
    rollback: "Adım kaldırılarak anında geri alınabilir.",
  },

  "QD-CICD-002": {
    whatItMeans: "Pipeline, kullanılan paketlerde bilinen güvenlik açığı olup olmadığını kontrol eden bir adım içermiyor.",
    whyItMatters: "Bu kontrol olmadan, bilinen bir CVE'ye sahip bir paket fark edilmeden production'a kadar ilerleyebilir.",
    howDetected: "Analiz, CI pipeline tanımında bağımlılık zafiyeti taraması yapan bir adıma (ör. `dotnet list package --vulnerable`, Dependabot) referans bulamadığında bu bulguyu üretir.",
    realWorldImpact: "Bilinen bir CVE'ye sahip bir paket, bu kontrol olmadan fark edilmeden production'a kadar ilerleyebilir (bkz. DEP-002/DEP-003).",
    references: ["OWASP Top 10 2021 — A06: Vulnerable and Outdated Components"],
    riskFlow: {
      rootCause: "CI'da dependency-scan adımı yok",
      vulnerability: "Bilinen zafiyetli paketler fark edilmiyor",
      potentialConsequence: "Zafiyetli paket production'a ilerliyor",
      recommendedAction: "Pipeline'a dependency-scan adımı ekle",
    },
    badExample: { lang: "yaml", code: `jobs:
  build:
    steps:
      - run: dotnet build` },
    goodExample: { lang: "yaml", code: `jobs:
  build:
    steps:
      - run: dotnet list package --vulnerable --include-transitive
      - run: dotnet build` },
    solutionSteps: [
      "Pipeline'a `dotnet list package --vulnerable --include-transitive` adımını ekleyin.",
      "Zafiyet bulunduğunda build'i kırmasını (veya en azından uyarı vermesini) sağlayın.",
      "Tespit edilen zafiyetli paketleri (bkz. DEP-002/DEP-003) güncelleyin.",
    ],
    verification:
      "Pipeline tanımında artık bir dependency-scan adımı bulunmalı ve bilinen zafiyetli bir paket eklendiğinde bu adımın başarısız olduğu doğrulanmalı.",
    impact: "Pipeline'a bir adım eklemek düşük risklidir; bulunan zafiyetli paketlerin ayrıca güncellenmesi gerekir.",
    rollback: "Adım kaldırılarak anında geri alınabilir.",
  },

  "QD-DOTNET-TEST-001": {
    whatItMeans: "Solution içinde xUnit/NUnit/MSTest paket referansı olan hiçbir proje bulunamadı.",
    whyItMatters:
      "Otomatik test olmadan her değişiklik, regresyon riskini manuel test etme yüküne veya hiç test edilmeme riskine bırakır; bu risk skorundaki Test Coverage Risk faktörünü doğrudan etkiler.",
    howDetected: "Analiz, solution içinde xUnit/NUnit/MSTest paket referansı olan hiçbir proje bulamadığında bu bulguyu üretir.",
    realWorldImpact: "Test projesi olmayan bir kod tabanında, her değişiklik manuel (ve genellikle eksik) test edilir; regresyon hataları production'a kadar fark edilmeden ilerler.",
    references: ["Martin Fowler — Practical Test Pyramid"],
    riskFlow: {
      rootCause: "Solution'da hiç test projesi yok",
      vulnerability: "Değişiklikler otomatik doğrulanamıyor",
      potentialConsequence: "Regresyon hataları fark edilmeden ilerliyor",
      recommendedAction: "Bir test projesi oluştur",
    },
    badExample: { lang: "text", code: `MySolution.sln
  └─ src/MyApp/MyApp.csproj   (tek proje, test projesi yok)` },
    goodExample: { lang: "text", code: `MySolution.sln
  ├─ src/MyApp/MyApp.csproj
  └─ tests/MyApp.Tests/MyApp.Tests.csproj  (xUnit)` },
    solutionSteps: [
      "`dotnet new xunit -o tests/MyApp.Tests` ile bir test projesi oluşturun.",
      "Test projesine ana projeye bir ProjectReference ekleyin.",
      "En kritik iş akışları (ör. ödeme, sipariş) için ilk testleri yazın.",
      "Test projesini CI pipeline'ına ekleyin (bkz. QD-DOTNET-TEST-004).",
    ],
    verification: "`dotnet test` komutu artık en az bir test projesini bulup çalıştırmalı.",
    impact: "Yeni bir test projesi oluşturmak ve en azından kritik yolları kapsayan testler eklemek gerekir; bir seferlik kurulum + süregelen bir pratiktir.",
    rollback: "Proje eklemenin geri alınacak bir riski yoktur — kaldırılması basittir ama test güvencesini de kaldırır.",
  },

  "QD-DOTNET-TEST-002": {
    whatItMeans: "Public bir service/sınıfın, adını yansıtan bir test dosyası (ör. `OrderService` için `OrderServiceTests`) yok.",
    whyItMatters: "Bu sınıfın davranışı değiştirildiğinde regresyonu yakalayacak hiçbir otomatik kontrol yoktur.",
    howDetected: "Analiz, public bir service/sınıf için adını yansıtan bir test dosyası/sınıfı bulamadığında bu bulguyu üretir.",
    realWorldImpact: "Bu sınıftaki bir hata düzeltmesi veya refactor, beklenmedik bir davranış değişikliğine yol açarsa, bunu yakalayacak hiçbir otomatik kontrol yoktur.",
    references: ["Martin Fowler — Practical Test Pyramid"],
    riskFlow: {
      rootCause: "Public service için test yok",
      vulnerability: "Davranış değişikliği doğrulanamıyor",
      potentialConsequence: "Sessiz regresyon riski",
      recommendedAction: "Sınıf için unit test ekle",
    },
    badExample: { lang: "text", code: `src/Services/OrderService.cs   (test karşılığı yok)` },
    goodExample: { lang: "text", code: `src/Services/OrderService.cs
tests/Services/OrderServiceTests.cs` },
    solutionSteps: [
      "Sınıfın ana public metodlarını listeleyin.",
      "Her metot için en az bir 'happy path' ve bir 'hata senaryosu' testi yazın.",
      "Bağımlılıkları (ör. repository) mock'layarak sınıfı izole test edin.",
    ],
    verification: "Yeni test dosyası `dotnet test` ile çalıştırıldığında geçmeli ve sınıfın ana davranışlarını kapsamalı.",
    impact: "Sınıfın ana senaryoları (happy path + en az bir hata senaryosu) için test eklemek; mevcut davranışı değiştirmez.",
    rollback: "Test dosyası kaldırılabilir ama bu güvenceyi de kaldırır.",
  },

  "QD-DOTNET-TEST-003": {
    whatItMeans:
      "Solution'da unit test projeleri var ama bileşenleri gerçek (veya gerçeğe yakın, ör. Testcontainers ile) bağımlılıklarla uçtan uca test eden bir integration test projesi yok.",
    whyItMatters:
      "Unit testler bağımlılıkları mock'layarak sınıfları izole test eder ama bileşenlerin BİRBİRİYLE doğru entegre olduğunu garanti etmez — mock/prod farkı ciddi hataları maskeleyebilir.",
    howDetected:
      "Analiz, solution'da unit test projeleri bulduğu halde, gerçek bağımlılıklarla çalışan ayrı bir integration test projesi bulamadığında bu bulguyu üretir.",
    realWorldImpact:
      "Bu session'da da doğrudan gözlemlendiği gibi, yalnızca mock'lanmış testler geçerken gerçek bir veritabanıyla entegrasyon bozuk olabilir — mock/prod farkı ciddi hataları maskeleyebilir.",
    references: ["Martin Fowler — Practical Test Pyramid", "Testcontainers documentation"],
    riskFlow: {
      rootCause: "Yalnızca mock tabanlı unit testler var",
      vulnerability: "Bileşenlerin birbiriyle gerçek entegrasyonu test edilmiyor",
      potentialConsequence: "Mock/prod farkı kaynaklı sessiz hatalar",
      recommendedAction: "Integration test projesi ekle",
    },
    badExample: { lang: "text", code: `tests/MyApp.UnitTests/   (yalnızca mock'lanmış testler)` },
    goodExample: { lang: "text", code: `tests/MyApp.UnitTests/
tests/MyApp.IntegrationTests/   (ör. Testcontainers + gerçek Postgres)` },
    solutionSteps: [
      "`dotnet new xunit -o tests/MyApp.IntegrationTests` ile ayrı bir proje oluşturun.",
      "Testcontainers (veya benzeri) ile gerçek bir veritabanı/mesaj kuyruğu örneği ayağa kaldırın.",
      "En kritik uçtan uca senaryoları (ör. bir API isteğinin veritabanına doğru yazdığını) bu projede test edin.",
    ],
    verification: "Integration test projesi, gerçek bir bağımlılık (ör. Postgres container) ile çalışıp geçmeli; mock kullanmamalı.",
    impact: "Yeni bir proje + test altyapısı (ör. Testcontainers) kurmak gerekir; CI süresini bir miktar uzatabilir.",
    rollback: "Proje kaldırılabilir ama entegrasyon güvencesi kaybolur.",
  },

  "QD-DOTNET-TEST-004": {
    whatItMeans: "Testler projede var olsa bile, CI pipeline tanımı onları otomatik olarak çalıştırmıyor.",
    whyItMatters:
      "Çalıştırılmayan testler zamanla 'kırık' hale gelebilir ve kimse fark etmez — testlerin var olması tek başına yeterli değildir, her build'de koşmaları gerekir.",
    howDetected: "Analiz, CI pipeline tanımında bir `dotnet test` (veya denk) adımı bulamadığında bu bulguyu üretir.",
    realWorldImpact: "Zamanla kırılan ama hiç çalıştırılmayan testler, geliştiricilere yanlış bir güven duygusu verir ('testlerimiz var' ama hiçbiri koşmuyor).",
    references: ["Continuous Integration best practices"],
    riskFlow: {
      rootCause: "CI pipeline'ında test çalıştırma adımı yok",
      vulnerability: "Testler zamanla kırılıp fark edilmiyor",
      potentialConsequence: "Yanlış güven duygusu, kırık testlerle çalışma",
      recommendedAction: "Pipeline'a dotnet test adımı ekle",
    },
    badExample: { lang: "yaml", code: `jobs:
  build:
    steps:
      - run: dotnet build` },
    goodExample: { lang: "yaml", code: `jobs:
  build:
    steps:
      - run: dotnet build
      - run: dotnet test` },
    solutionSteps: [
      "Pipeline YAML'ına `dotnet build` adımından sonra bir `dotnet test` adımı ekleyin.",
      "Testlerin pull request'lerde zorunlu bir kontrol (required check) olmasını sağlayın.",
      "Mevcut kırık testleri (varsa) düzeltin veya bilinçli olarak `Skip` ile işaretleyin.",
    ],
    verification: "Bir pull request açıldığında, CI'da test adımının gerçekten çalıştığı ve sonucun (geçti/kaldı) görüntülendiği doğrulanmalı.",
    impact: "Pipeline'a bir adım eklemek düşük risklidir; mevcut testler kırıksa bu adım build'i kırmızıya çevirir (istenen davranış budur).",
    rollback: "Adım kaldırılarak anında geri alınabilir.",
  },

  "QD-DOTNET-TEST-005": {
    whatItMeans: "Testler ve CI'da çalıştırma adımı olsa bile, kod kapsamını (coverage) ölçen bir araç (ör. coverlet) yapılandırılmamış.",
    whyItMatters:
      "Coverage ölçümü olmadan, testlerin kodun ne kadarını gerçekten egzersiz ettiği bilinmez — 'testler var' ile 'kritik yollar test edildi' aynı şey değildir.",
    howDetected: "Analiz, test çalıştırma adımında coverage toplama (ör. `--collect:\"XPlat Code Coverage\"`) yapılandırması bulamadığında bu bulguyu üretir.",
    realWorldImpact: "Coverage ölçülmeden, %90 testin aslında kodun yalnızca %20'sini egzersiz ettiği (geri kalan %80'in test edilmediği) fark edilmeyebilir.",
    references: ["coverlet documentation"],
    riskFlow: {
      rootCause: "Coverage aracı yapılandırılmamış",
      vulnerability: "Testlerin gerçek kapsamı bilinmiyor",
      potentialConsequence: "Kritik kod yolları test edilmeden kalabilir",
      recommendedAction: "Coverage aracı + eşik ekle",
    },
    badExample: { lang: "bash", code: `dotnet test` },
    goodExample: { lang: "bash", code: `dotnet test --collect:"XPlat Code Coverage"` },
    solutionSteps: [
      "Test projesine `coverlet.collector` paketini ekleyin.",
      "CI'da `dotnet test --collect:\"XPlat Code Coverage\"` komutunu çalıştırın.",
      "İsteğe bağlı olarak bir minimum coverage eşiği (ör. %70) tanımlayıp CI'da zorunlu kılın.",
    ],
    verification: "Test çalıştırması sonunda bir coverage raporu (ör. Cobertura XML) üretilmeli ve CI artifact'ı olarak saklanabilmeli.",
    impact: "Coverage aracı eklemek düşük risklidir; genellikle bir eşik (ör. %70) CI'da zorunlu kılınabilir.",
    rollback: "Araç/adım kaldırılarak anında geri alınabilir.",
  },

  "QD-DOTNET-QUAL-001": {
    whatItMeans: "Bir metodun içindeki dallanma (if/else, switch, döngü vb.) sayısı, metodun anlaşılmasını ve test edilmesini zorlaştıracak kadar yüksek.",
    whyItMatters:
      "Yüksek karmaşıklık, kodu okuyan geliştiricinin hatayı fark etmesini zorlaştırır ve tüm olası yolları test etmek için üstel sayıda test case gerektirir.",
    howDetected: "Analiz, bir metodun cyclomatic complexity değerini (dallanma sayısına dayalı standart bir metrik) hesaplar ve belirlenen eşiği aştığında bu bulguyu üretir.",
    realWorldImpact: "Yüksek karmaşıklıktaki bir metotta yapılan küçük bir değişiklik, beklenmedik bir dal kombinasyonunda hataya yol açabilir.",
    references: ["McCabe Cyclomatic Complexity metric"],
    riskFlow: {
      rootCause: "Metotta çok fazla dallanma var",
      vulnerability: "Tüm yollar zihinsel olarak takip edilemiyor",
      potentialConsequence: "Değişiklik sırasında beklenmedik hata",
      recommendedAction: "Metodu küçük parçalara böl",
    },
    badExample: { lang: "csharp", code: `public decimal CalculateDiscount(Order o)
{
    if (o.Total > 1000) { if (o.IsVip) { /* ... */ } else if (o.IsNew) { /* ... */ } }
    else if (o.HasCoupon) { /* ... */ } // 10+ dallanma devam ediyor
    return 0;
}` },
    goodExample: { lang: "csharp", code: `public decimal CalculateDiscount(Order o) =>
    _discountStrategies.First(s => s.AppliesTo(o)).Calculate(o);
// Her strateji ayrı, küçük bir sınıfta test edilir` },
    solutionSteps: [
      "Metodun farklı sorumluluklarını (ör. her büyük if/else dalı) belirleyin.",
      "Her sorumluluğu ayrı, küçük bir metoda veya sınıfa (ör. Strategy pattern) çıkarın.",
      "Ana metodu, bu küçük parçaları çağıran basit bir orkestrasyon haline getirin.",
    ],
    verification: "Refactor sonrası metodun cyclomatic complexity değeri eşiğin altına inmeli ve mevcut testler değişmeden geçmeye devam etmeli.",
    impact: "Metodu küçük, tek sorumluluklu parçalara (ör. Strategy pattern) bölmek; davranışı koruyarak orta ölçekli bir refactor gerektirir.",
    rollback: "Refactor adım adım yapılırsa her adım bağımsız olarak geri alınabilir.",
  },

  "QD-DOTNET-QUAL-002": {
    whatItMeans: "Bir metot, tek bir okunabilir ekranda sığmayacak kadar (genellikle 50-100+ satır) uzun.",
    whyItMatters: "Uzun metotlar genellikle birden fazla sorumluluğu üstlenir, anlaşılması ve değiştirilmesi zordur ve bir hatayı izole etmek daha fazla zaman alır.",
    howDetected: "Analiz, bir metodun satır sayısını belirlenen eşikle karşılaştırır ve eşiği aştığında bu bulguyu üretir.",
    realWorldImpact: "120 satırlık bir metotta bir hata ararken, geliştirici metodun tamamını zihinsel olarak takip etmek zorunda kalır; bu da hata ayıklama süresini uzatır.",
    references: ["Clean Code — Extract Method refactoring"],
    riskFlow: {
      rootCause: "Metot çok uzun (birden fazla sorumluluk)",
      vulnerability: "Anlaşılması ve değiştirilmesi zor",
      potentialConsequence: "Hata ayıklama ve bakım maliyeti artıyor",
      recommendedAction: "Extract Method ile böl",
    },
    badExample: { lang: "csharp", code: `public async Task ProcessOrderAsync(Order o)
{
    // ... 120 satır: doğrulama + fiyatlandırma + ödeme + email + loglama hepsi burada
}` },
    goodExample: { lang: "csharp", code: `public async Task ProcessOrderAsync(Order o)
{
    Validate(o);
    await ApplyPricingAsync(o);
    await ChargePaymentAsync(o);
    await SendConfirmationEmailAsync(o);
}` },
    solutionSteps: [
      "Metodun mantıksal bloklarını (ör. doğrulama, hesaplama, kayıt) belirleyin.",
      "Her bloğu, anlamlı bir isimle ayrı bir metoda çıkarın (Extract Method).",
      "Ana metodu, bu alt metotları sırayla çağıran kısa bir akış haline getirin.",
    ],
    verification: "Refactor sonrası ana metot önemli ölçüde kısalmalı (genellikle bir ekrana sığmalı) ve davranış testlerle doğrulanmalı.",
    impact: "Metodu anlamlı, isimlendirilmiş alt metotlara ayırmak (Extract Method); davranış korunur, yalnızca organizasyon değişir.",
    rollback: "Extract Method adımları bağımsız commit'ler olarak yapılırsa tek tek geri alınabilir.",
  },

  "QD-DOTNET-QUAL-003": {
    whatItMeans: "Bir `catch` bloğu yakaladığı exception ile hiçbir şey yapmıyor — ne loglama, ne yeniden fırlatma, ne de anlamlı bir kurtarma işlemi.",
    whyItMatters:
      "Hata sessizce yutulur; sistem 'çalışıyor gibi' görünmeye devam eder ama aslında bir işlem başarısız olmuştur — bu, production'da teşhis edilmesi en zor hata sınıflarından biridir.",
    howDetected: "Analiz, bir `catch` bloğunun gövdesinin tamamen boş olduğunu tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "Production'da sessizce yutulan bir hata (ör. bir bildirim gönderiminin başarısız olması), kullanıcı şikayet edene kadar fark edilmeyebilir ve kök neden logsuz olduğu için bulunması çok zaman alır.",
    references: ["CWE-390: Detection of Error Condition Without Action"],
    riskFlow: {
      rootCause: "Catch bloğu tamamen boş",
      vulnerability: "Hata hiçbir iz bırakmadan yutuluyor",
      potentialConsequence: "Production sorunu sessizce devam ediyor",
      recommendedAction: "En azından loglama ekle",
    },
    badExample: { lang: "csharp", code: `try { await _emailSender.SendAsync(msg); }
catch { }` },
    goodExample: { lang: "csharp", code: `try { await _emailSender.SendAsync(msg); }
catch (Exception ex) { _logger.LogError(ex, "E-posta gönderilemedi: {To}", msg.To); }` },
    solutionSteps: [
      "catch bloğuna en azından bir loglama ifadesi (`_logger.LogError`) ekleyin.",
      "Hatanın iş akışı için kritik olup olmadığına karar verin; kritikse yeniden fırlatın veya kullanıcıya bildirin.",
      "Gerçekten yoksayılması gereken, nadir ve beklenen bir durumsa, bunu bir yorumla neden yoksayıldığını açıklayın.",
    ],
    verification: "Hatayı kasıtlı olarak tetiklediğinizde (ör. test ortamında), artık loglarda bir kayıt görünmeli.",
    impact: "En azından loglama eklemek gerekir; iş kuralına göre yeniden deneme veya kullanıcıya bildirim de gerekebilir.",
    rollback: "Loglama eklemek davranışı değiştirmez (hata hâlâ yutulur, yalnızca görünür hale gelir), bu yüzden risksizdir.",
  },

  "QD-DOTNET-QUAL-004": {
    whatItMeans:
      "QUAL-003'e benzer ama daha az aşırı bir durum: catch bloğu bir şey yapıyor (ör. bir varsayılan değer döndürüyor) ama orijinal hatayı ne loglanıyor ne de üst katmana bildiriyor.",
    whyItMatters: "Hata hakkında hiçbir iz kalmadığı için, bir sorun oluştuğunda kök nedeni araştırmak neredeyse imkansız hale gelir.",
    howDetected: "Analiz, bir catch bloğunun bir şey yaptığını ama orijinal exception'ı ne logladığını ne de yeniden fırlattığını tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact: "Bir harici API çağrısı sürekli başarısız oluyor ama kod sessizce null döndürüyorsa, asıl sorun günlerce fark edilmeyebilir.",
    references: ["CWE-390: Detection of Error Condition Without Action"],
    riskFlow: {
      rootCause: "Catch bloğu hatayı sessizce yutuyor",
      vulnerability: "Hata hakkında hiçbir iz kalmıyor",
      potentialConsequence: "Kök neden araştırması neredeyse imkansız",
      recommendedAction: "Loglama ekle",
    },
    badExample: { lang: "csharp", code: `try { return await _client.GetAsync(url); }
catch { return null; }` },
    goodExample: { lang: "csharp", code: `try { return await _client.GetAsync(url); }
catch (Exception ex) { _logger.LogWarning(ex, "GET {Url} başarısız, null dönülüyor.", url); return null; }` },
    solutionSteps: [
      "catch bloğuna, en azından uyarı seviyesinde bir loglama ekleyin.",
      "Hata sıklığını izlemek için (isteğe bağlı) bir metrik/sayaç ekleyin.",
      "Çağıranın hatadan haberdar olması gerekiyorsa, bir Result tipi veya nullable dönüş yerine anlamlı bir sinyal kullanmayı değerlendirin.",
    ],
    verification: "Hata senaryosunu tetiklediğinizde, davranış aynı kalmalı (ör. hâlâ null dönmeli) ama artık loglarda görünür olmalı.",
    impact: "Loglama eklemek davranışı değiştirmez; yalnızca görünürlük kazandırır.",
    rollback: "Risksiz, tek satırlık bir ekleme.",
  },

  "QD-DOTNET-QUAL-005": {
    whatItMeans: "Asenkron bir metot, `.Result` veya `.Wait()` gibi senkron bir şekilde bloklanarak çağrılıyor (`await` yerine).",
    whyItMatters:
      "Bu, özellikle ASP.NET gibi senkronizasyon context'i olan ortamlarda thread pool açlığına (thread starvation) ve bazen deadlock'a yol açabilen bilinen bir anti-pattern'dir.",
    howDetected: "Analiz, bir `Task`/`Task<T>` dönen çağrının `.Result` veya `.Wait()` ile senkron olarak bloklandığını (await kullanılmadığını) tespit ettiğinde bu bulguyu üretir.",
    realWorldImpact:
      "ASP.NET (klasik) gibi senkronizasyon context'i olan ortamlarda, `.Result` kullanımı yüksek yük altında thread pool açlığına ve hatta deadlock'a yol açabilen, iyi bilinen bir production kesinti nedenidir.",
    references: ["Stephen Cleary — Don't Block on Async Code", "Microsoft — Async programming best practices"],
    riskFlow: {
      rootCause: "Async çağrı .Result/.Wait() ile bloklanıyor",
      vulnerability: "Thread pool açlığı/deadlock riski oluşuyor",
      potentialConsequence: "Yük altında performans düşüşü veya kesinti",
      recommendedAction: "await ile asenkron zinciri tamamla",
    },
    badExample: { lang: "csharp", code: `var result = _httpClient.GetAsync(url).Result;` },
    goodExample: { lang: "csharp", code: `var result = await _httpClient.GetAsync(url);` },
    solutionSteps: [
      "`.Result`/`.Wait()` çağrısını `await` ile değiştirin.",
      "Çağıran metodu `async Task`/`async Task<T>` olarak işaretleyin ('async all the way').",
      "Bu değişikliğin çağrı zincirinde yukarı doğru (controller'a kadar) yayılması gerekebileceğini unutmayın.",
    ],
    verification: "Yüksek eşzamanlı istek altında (ör. bir load test ile) thread pool açlığı belirtileri (artan gecikme, timeout) gözlenmemeli.",
    impact: "Çağıran metodun da async/await zincirine dahil edilmesi gerekir ('async all the way') — bu bazen çağrı zincirinde yukarı doğru yayılan bir değişiklik gerektirir.",
    rollback: "`await`'in `.Result`'a geri dönüştürülmesi teknik olarak mümkündür ama bloklanma riskini geri getirir; önerilmez.",
  },

  "QD-DOTNET-SEC-006": {
    whatItMeans: "TLS sertifika doğrulaması devre dışı bırakılmış (callback koşulsuz `true` döndürüyor ya da `DangerousAcceptAnyServerCertificateValidator` kullanılıyor) veya eski/güvensiz bir TLS/SSL protokol sürümü zorlanıyor.",
    whyItMatters: "Sertifika doğrulanmadığında istemci, sahte bir sunucuya da güvenle bağlanır; ağdaki bir saldırgan trafiği okuyabilir ve değiştirebilir (man-in-the-middle).",
    howDetected: "Analiz, `ServerCertificateCustomValidationCallback`/`ServerCertificateValidationCallback` atamasının gövdesinin sabit `true` olduğunu, `DangerousAcceptAnyServerCertificateValidator` kullanımını veya `SecurityProtocol`'e Ssl3/Tls/Tls11 atanmasını sözdizimi düzeyinde tespit eder.",
    realWorldImpact: "Geliştirme sırasında 'sertifika hatasını geçmek için' eklenen tek satırlık bir `=> true` üretime sızar ve ödeme/kimlik doğrulama çağrıları dinlenebilir hale gelir.",
    references: ["CWE-295: Improper Certificate Validation", "OWASP Top 10 2021 — A02: Cryptographic Failures"],
    riskFlow: {
      rootCause: "Sertifika hatasını susturmak için doğrulama kapatılmış",
      vulnerability: "Sunucu kimliği doğrulanmıyor",
      potentialConsequence: "MITM ile trafik okunur/değiştirilir",
      recommendedAction: "Doğrulamayı geri aç; geçerli sertifika/CA kullan",
    },
    badExample: { lang: "csharp", code: `var handler = new HttpClientHandler {
    ServerCertificateCustomValidationCallback = (_, _, _, _) => true
};` },
    goodExample: { lang: "csharp", code: `// Varsayılan doğrulamayı kullanın; özel CA için sertifikayı güven deposuna ekleyin.
var client = new HttpClient();` },
    solutionSteps: [
      "Callback atamasını/`DangerousAcceptAnyServerCertificateValidator` kullanımını kaldırın.",
      "Test ortamında self-signed sertifika gerekiyorsa sertifikayı güven deposuna ekleyin veya yalnızca parmak izi (thumbprint) eşleşmesini kabul edin.",
      "`SecurityProtocol` ataması yerine işletim sistemi varsayılanlarını kullanın (TLS 1.2+).",
    ],
    verification: "Geçersiz/self-signed sertifikalı bir uç noktaya yapılan istek artık bir `AuthenticationException` ile başarısız olmalı.",
    impact: "Daha önce sessizce geçen geçersiz sertifikalı bağlantılar hata vermeye başlar; gerçek sertifika sorunları görünür olur.",
    rollback: "Değişiklik geri alınabilir; ancak doğrulamayı yeniden kapatmak kalıcı çözüm değildir.",
  },

  "QD-DOTNET-SEC-007": {
    whatItMeans: "Token, parola, OTP, salt, nonce gibi güvenlik değerleri `System.Random` ile üretiliyor; bu sınıf kriptografik olarak güvenli değildir.",
    whyItMatters: "`System.Random` çıktısı tohumdan (seed) deterministik olarak türetilir; birkaç çıktı gözlemleyen bir saldırgan sonraki değerleri tahmin edebilir.",
    howDetected: "Analiz, `new Random()` / `Random.Shared` kullanımını bulur ve yalnızca çevreleyen metot/değişken/sınıf adı güvenlik terimi (token, password, otp, salt, session…) içeriyorsa raporlar.",
    realWorldImpact: "Tahmin edilebilir parola sıfırlama kodları ve oturum belirteçleri, hesap ele geçirmenin klasik nedenidir.",
    references: ["CWE-338: Use of Cryptographically Weak PRNG", "OWASP Top 10 2021 — A02: Cryptographic Failures"],
    riskFlow: {
      rootCause: "Güvenlik değeri kriptografik olmayan PRNG ile üretiliyor",
      vulnerability: "Çıktılar tahmin edilebilir",
      potentialConsequence: "Token/OTP tahmini ile hesap ele geçirme",
      recommendedAction: "RandomNumberGenerator kullan",
    },
    badExample: { lang: "csharp", code: `var token = new Random().Next(100000, 999999).ToString();` },
    goodExample: { lang: "csharp", code: `var token = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
// ya da: Convert.ToHexString(RandomNumberGenerator.GetBytes(32))` },
    solutionSteps: [
      "`System.Random` yerine `System.Security.Cryptography.RandomNumberGenerator` kullanın.",
      "Belirteçler için en az 128 bit entropi (16+ bayt) üretin.",
      "Eski belirteçleri geçersiz kılın.",
    ],
    verification: "Üretilen değerlerin kaynağı `RandomNumberGenerator` olmalı; birim testinde aynı tohumla tekrar üretilebilir olmamalı.",
    impact: "Davranış değişmez; yalnızca üretilen değerler tahmin edilemez hale gelir.",
    rollback: "Güvenli bir şekilde geri alınabilir; ancak eski sürüm zafiyetlidir.",
  },

  "QD-DOTNET-SEC-008": {
    whatItMeans: "Razor/cshtml/razor bileşeninde `Html.Raw(değişken)` veya `(MarkupString)değişken` ile HTML kaçışsız yazdırılıyor.",
    whyItMatters: "Razor varsayılan olarak çıktıyı HTML-encode eder; `Html.Raw` bu korumayı kapatır. Değer kullanıcı girdisinden geliyorsa saldırgan sayfaya betik enjekte edebilir (XSS).",
    howDetected: "Analiz, görünüm dosyalarında `Html.Raw(` ve `(MarkupString)` kullanımlarını arar; argümanı sabit bir string literal olan kullanımları güvenli sayar.",
    realWorldImpact: "Depolanan XSS ile bir yorum alanına yazılan betik, sayfayı görüntüleyen her kullanıcının oturumunu çalabilir.",
    references: ["CWE-79: Cross-site Scripting", "OWASP Top 10 2021 — A03: Injection"],
    riskFlow: {
      rootCause: "Çıktı kaçışı manuel kapatılmış",
      vulnerability: "Kullanıcı verisi HTML olarak yorumlanıyor",
      potentialConsequence: "XSS ile oturum/veri çalma",
      recommendedAction: "Varsayılan encode'a dön ya da girdiyi sanitize et",
    },
    badExample: { lang: "razor", code: `<div>@Html.Raw(Model.Comment)</div>` },
    goodExample: { lang: "razor", code: `<div>@Model.Comment</div>
@* HTML gerekiyorsa sunucuda HtmlSanitizer ile temizleyin *@` },
    solutionSteps: [
      "`Html.Raw`/`MarkupString` kullanımını kaldırıp varsayılan kaçışlı çıktıyı kullanın.",
      "Zengin HTML gerekiyorsa değeri kaydederken/gösterirken bir HTML sanitizer'dan geçirin.",
      "Content-Security-Policy başlığı ekleyerek derinlemesine savunma sağlayın.",
    ],
    verification: "`<script>alert(1)</script>` içeren bir değer girildiğinde sayfada betik çalışmamalı, metin olarak görünmeli.",
    impact: "HTML biçimlendirmesi gösteren alanlar düz metin görünür; sanitize edilmiş HTML ile korunabilir.",
    rollback: "Geri alınabilir; ancak güvenlik açığını yeniden açar.",
  },

  "QD-DOTNET-CONFIG-004": {
    whatItMeans: "Bir yapılandırma dosyası (appsettings*.json, web.config, app.config) ayrıştırılamadı; içeriği güvenlik denetiminden geçirilemedi.",
    whyItMatters: "Ayrıştırılamayan dosyada gömülü bir secret ya da riskli bayrak olsa bile diğer kurallar onu göremez; ayrıca uygulama bu dosyayla çalışma zamanında da başlamayabilir.",
    howDetected: "Analiz, JSON (yorum ve sondaki virgüller tolere edilerek) ya da XML ayrıştırması hata verdiğinde bu bulguyu üretir.",
    realWorldImpact: "Bozuk bir `appsettings.Production.json` dağıtımda uygulamanın açılmamasına ya da sessizce varsayılan değerlere dönmesine yol açar.",
    references: ["Qodrion — config analizi kapsamı"],
    riskFlow: {
      rootCause: "Geçersiz JSON/XML söz dizimi",
      vulnerability: "Dosya denetlenemiyor",
      potentialConsequence: "Gizli kalan secret/risk ve dağıtım hatası",
      recommendedAction: "Söz dizimini düzelt",
    },
    badExample: { lang: "json", code: `{ "ConnectionStrings": { "Default": "..." ` },
    goodExample: { lang: "json", code: `{ "ConnectionStrings": { "Default": "..." } }` },
    solutionSteps: ["Dosyayı bir JSON/XML doğrulayıcıyla açıp söz dizimi hatasını düzeltin.", "Düzeltmeden sonra taramayı yeniden çalıştırın."],
    verification: "Dosya hatasız ayrışmalı ve bulgu kaybolmalı.",
    impact: "Düşük; yalnızca söz dizimi düzeltilir.",
    rollback: "Dosya sürüm kontrolünden geri alınabilir.",
  },

  "QD-DOTNET-CONFIG-005": {
    whatItMeans: "csproj/Directory.Build.* içinde üretim derlemesini zayıflatan bir MSBuild ayarı var: `Optimize=false` (Release/koşulsuz) veya `EnableUnsafeBinaryFormatterSerialization=true`.",
    whyItMatters: "Optimize edilmemiş çıktı daha yavaş ve büyüktür; BinaryFormatter'ı yeniden etkinleştirmek güvensiz serileştirme (uzaktan kod çalıştırma) riskini geri getirir.",
    howDetected: "Analiz, proje dosyalarındaki PropertyGroup'ları okur; yalnızca Debug koşullu gruplar dışındaki ilgili ayarları raporlar.",
    realWorldImpact: "Debug ayarıyla yayınlanan bir servis, aynı yükte belirgin biçimde daha fazla CPU harcar.",
    references: ["CWE-502: Deserialization of Untrusted Data", "Microsoft Docs — BinaryFormatter security guide"],
    riskFlow: {
      rootCause: "Geliştirme ayarı üretim yapılandırmasına sızmış",
      vulnerability: "Optimize edilmeyen/güvensiz derleme",
      potentialConsequence: "Performans kaybı ve güvensiz serileştirme",
      recommendedAction: "Ayarı kaldır ya da Debug koşuluna al",
    },
    badExample: { lang: "xml", code: `<PropertyGroup>
  <Optimize>false</Optimize>
</PropertyGroup>` },
    goodExample: { lang: "xml", code: `<PropertyGroup Condition="'$(Configuration)'=='Debug'">
  <Optimize>false</Optimize>
</PropertyGroup>` },
    solutionSteps: ["Ayarı kaldırın veya yalnızca Debug yapılandırmasına koşullayın.", "BinaryFormatter yerine System.Text.Json gibi güvenli bir serileştirici kullanın."],
    verification: "Release derlemesinde `Optimize` true olmalı; BinaryFormatter kullanılmamalı.",
    impact: "Release çıktısı küçülür ve hızlanır.",
    rollback: "Ayar eski haline döndürülebilir.",
  },

  "QD-DOTNET-DEP-004": {
    whatItMeans: "Bir NuGet paketi joker (`1.*`, `*`) ya da açık uçlu aralıkla (`[1.0,)`) sürümlenmiş; derleme her çözümlemede farklı sürüm alabilir.",
    whyItMatters: "Tekrarlanabilir olmayan derleme, hata ayıklamayı zorlaştırır ve zafiyetli/bozuk bir sürümün haberiniz olmadan yüklenmesine izin verir (tedarik zinciri riski).",
    howDetected: "Analiz, csproj `PackageReference` ve `Directory.Packages.props` `PackageVersion` sürüm metinlerinde `*` veya `,)` ile biten aralıkları arar.",
    realWorldImpact: "Bir paketin kötü niyetli ya da kırıcı yeni sürümü yayımlandığında, joker kullanan her derleme onu otomatik çeker.",
    references: ["OWASP Top 10 2021 — A06: Vulnerable and Outdated Components", "NuGet — Package versioning"],
    riskFlow: {
      rootCause: "Sürüm sabitlenmemiş",
      vulnerability: "Derleme çıktısı zamanla değişiyor",
      potentialConsequence: "Beklenmedik/zafiyetli paket sürümü",
      recommendedAction: "Sürümü sabitle; lock dosyası kullan",
    },
    badExample: { lang: "xml", code: `<PackageReference Include="Serilog" Version="3.*" />` },
    goodExample: { lang: "xml", code: `<PackageReference Include="Serilog" Version="3.1.1" />` },
    solutionSteps: ["Sürümü belirli bir değere sabitleyin.", "`RestorePackagesWithLockFile` ile packages.lock.json kullanmayı değerlendirin.", "Güncellemeleri Dependabot/Renovate ile kontrollü alın."],
    verification: "Tüm PackageReference/PackageVersion sürümleri belirli (joker içermeyen) olmalı.",
    impact: "Güncellemeler artık otomatik gelmez; bilinçli yükseltme gerekir.",
    rollback: "Joker geri eklenebilir; önerilmez.",
  },

  "QD-CICD-003": {
    whatItMeans: "CI pipeline'ında tedarik zinciri riski var: üçüncü taraf action değişken bir dala (main/master) bağlı, `permissions: write-all`, `curl | bash` ile betik çalıştırma veya `pull_request_target` ile PR kodunun checkout edilmesi.",
    whyItMatters: "Pipeline gizli anahtarlara ve yazma yetkisine sahiptir; sabitlenmemiş bir bağımlılık ya da güvenilmeyen PR kodu bu yetkiyi ele geçirmek için kullanılabilir.",
    howDetected: "Analiz, yorum satırları atıldıktan sonra CI dosyası metninde bu desenleri arar (sürüm etiketli action'lar raporlanmaz) ve dosya başına en ciddi riski raporlar.",
    realWorldImpact: "2025'teki tj-actions/changed-files olayında etiketi ele geçirilen bir action, yüzlerce deponun secret'larını CI günlüklerine sızdırdı.",
    references: ["OpenSSF — Scorecard: Pinned-Dependencies", "GitHub Docs — Security hardening for GitHub Actions"],
    riskFlow: {
      rootCause: "Pipeline bağımlılıkları ve yetkileri gevşek",
      vulnerability: "Güvenilmeyen kod/bağımlılık yetkili bağlamda çalışıyor",
      potentialConsequence: "Secret sızıntısı ve depo ele geçirme",
      recommendedAction: "SHA ile sabitle, yetkiyi daralt",
    },
    badExample: { lang: "yaml", code: `permissions: write-all
steps:
  - uses: some-org/some-action@v1
  - run: curl -sSL https://example.com/install.sh | bash` },
    goodExample: { lang: "yaml", code: `permissions:
  contents: read
steps:
  - uses: some-org/some-action@0123456789abcdef0123456789abcdef01234567 # v1.2.3` },
    solutionSteps: ["Üçüncü taraf action'ları dal adı yerine sürüm etiketine, tercihen tam commit SHA'sına sabitleyin.", "`permissions` bloğunu en az yetkiyle tanımlayın.", "Betikleri indirip doğruladıktan sonra çalıştırın; `pull_request_target` ile PR kodunu checkout etmeyin."],
    verification: "Pipeline dosyasında SHA'sız üçüncü taraf action, write-all ve curl|bash kalmamalı.",
    impact: "Action güncellemeleri artık elle (veya Dependabot ile) yapılır.",
    rollback: "Değişiklikler sürüm kontrolünden geri alınabilir.",
  },
};

export function getRuleKnowledge(ruleId: string): RuleKnowledge | undefined {
  return RULE_KNOWLEDGE_BASE[ruleId];
}
