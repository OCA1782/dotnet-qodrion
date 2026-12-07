"use client";

import {
  AlertTriangle,
  BookOpen,
  CheckCircle2,
  ClipboardList,
  FileText,
  FolderGit2,
  GitCommitHorizontal,
  Lock,
  ScanLine,
  ScrollText,
  Settings as SettingsIcon,
  ShieldCheck,
  Sparkles,
  UserCog,
} from "lucide-react";
import type { LucideIcon } from "lucide-react";

import { BackLink } from "@/components/ui/back-link";
import { Card, CardContent } from "@/components/ui/card";
import { cn } from "@/lib/utils";

const TOC = [
  { id: "nedir", label: "Qodrion Nedir?" },
  { id: "akis", label: "Temel İş Akışı" },
  { id: "ekranlar", label: "Ekran Rehberi" },
  { id: "roller", label: "Roller ve Yetkiler" },
  { id: "sss", label: "Sık Sorulan Sorular" },
];

export default function GuidePage() {
  return (
    <div className="mx-auto flex max-w-6xl gap-10">
      <nav className="sticky top-10 hidden h-fit w-48 shrink-0 flex-col gap-1 lg:flex">
        <p className="mb-2 px-3 text-xs font-semibold tracking-wider text-muted-foreground uppercase">İçindekiler</p>
        {TOC.map((item) => (
          <a
            key={item.id}
            href={`#${item.id}`}
            className="rounded-lg px-3 py-1.5 text-sm text-muted-foreground transition-colors hover:bg-muted hover:text-foreground"
          >
            {item.label}
          </a>
        ))}
      </nav>

      <div className="min-w-0 flex-1 space-y-12 pb-16">
        <BackLink label="Geri Dön" />
        <div className="flex items-center gap-3.5">
          <div className="flex size-11 items-center justify-center rounded-xl bg-gradient-to-br from-primary/25 to-primary/5 text-primary shadow-sm">
            <BookOpen className="size-5" />
          </div>
          <div>
            <h1 className="text-2xl font-semibold tracking-tight">Kullanım Kılavuzu</h1>
            <p className="text-sm text-muted-foreground">
              Qodrion&apos;u hiç kullanmamış biri için baştan sona iş akışı ve ekranlar.
            </p>
          </div>
        </div>

        <Section id="nedir" title="Qodrion Nedir?" icon={ShieldCheck}>
          <p>
            Qodrion, .NET kod tabanlarınız için <strong>local-first</strong> çalışan bir yazılım
            kalite/güvenlik/modernizasyon yönetişim platformudur. &quot;Local-first&quot; şu anlama
            gelir: gerçek kaynak kodunuz ve dosya yollarınız <strong>hiçbir zaman bu makineden
            dışarı çıkmaz</strong> — yalnızca tarama sonucunda üretilen bulgular (kural kimliği,
            dosya adı, satır numarası gibi metadata) saklanır.
          </p>
          <p>
            Platform üç temel ilkeyle çalışır:
          </p>
          <ul className="list-disc space-y-1.5 pl-5">
            <li>
              <strong>Evidence-first:</strong> her bulgu, somut bir kanıta (dosya/satır, kural
              kimliği) dayanır; tahmin veya genel tavsiye üretilmez.
            </li>
            <li>
              <strong>Deterministic risk scoring:</strong> risk skoru, sabit ve açık bir formülle
              (Severity/Business Criticality/Blast Radius/Test Coverage/Confidence) hesaplanır —
              kara kutu değildir.
            </li>
            <li>
              <strong>Human-approved remediation:</strong> hiçbir değişiklik otomatik
              uygulanmaz/commit edilmez; her düzeltme önerisi bir insanın (Approver)
              onayından geçer.
            </li>
          </ul>
        </Section>

        <Section id="akis" title="Temel İş Akışı" icon={ScanLine}>
          <p className="mb-6">
            Qodrion&apos;u ilk kez kullanıyorsanız, aşağıdaki 6 adım tipik bir döngüyü özetler.
            Her adımın altında, o işlemi hangi ekranda yapacağınız belirtilir. Proje, tarama sonucu ve
            bulgular ekranlarının üstündeki <strong>iş akışı şeridi</strong> bu 6 adımı gösterir: tamamlananlar
            yeşil, şu an yapmanız gereken adım mavi vurgulu; şeridin altındaki düğme sizi sıradaki ekrana götürür.
            Adımlara tıklayarak ilgili ekrana (ör. önceki bir adıma) istediğiniz zaman dönebilirsiniz.
          </p>
          <ol className="space-y-6">
            <Step
              number={1}
              title="Proje Ekle"
              location="Projeler → + Yeni Proje"
              description="Proje adını yazın, 'Local Klasör' sekmesinde klasörü 'Gözat' ile seçin (veya yolu elle yazın) ya da 'Git Repo' sekmesinde bir depo adresi verin. Yalnızca tanımlı tarama kökleri altındaki klasörler seçilebilir. Proje eklenince projenin sayfasına gidersiniz; arka planda otomatik bir 'fingerprint' analizi teknoloji yığınını (modern/legacy .NET, Docker vb.) tespit eder. 'Tech Stack: Hazır', projenin taranmaya hazır olduğu anlamına gelir — henüz bulgu yoktur."
            />
            <Step
              number={2}
              title="Tarama Başlat"
              location="Projeler → satırdaki 'Tarama Başlat' veya Proje detay → Yeni Scan Başlat"
              description="Klasör, projenin daha önce kullanılan yoluyla hazır gelir (değiştirilebilir). Tarama türünü (Full/Incremental/Differential), isteğe bağlı olarak çalışacak analyzer'ları (boş bırakırsanız hepsi çalışır), zaman aşımını ve build/test çalıştırmayı seçebilirsiniz. Başlatınca tarama sonucu sayfasına gidersiniz; sayfa tarama bitene kadar kendiliğinden güncellenir."
            />
            <Step
              number={3}
              title="Risk Skorunu Oku"
              location="Proje detay → Son Tarama Sonucu veya Scan Sonucu"
              description="Tarama bitince 0-100 arası bir risk skoru ve bir Gate sonucu (Pass/Warn/Block) görürsünüz. Block, ya skor eşiği aşıldığında ya da Critical+Security kategorisinde bir bulgu varlığında otomatik tetiklenir — bu durumda ilerlemeden önce bulguları ele almanız beklenir."
            />
            <Step
              number={4}
              title="Bulguları İncele"
              location="Scan Sonucu / Proje detay → Bulguları incele"
              description="Her bulgunun kuralını, kategorisini, önem derecesini ve hangi dosya/satırda olduğunu görürsünüz. Bir satıra tıklayarak kanıtı ve remediation önerisini (varsa) görebilirsiniz."
            />
            <Step
              number={5}
              title="Remediation Planı Oluştur (opsiyonel)"
              location="Bulgular → bulgu seç → Remediation Planı Oluştur"
              description="Düzeltmek istediğiniz bulguları işaretleyip bir plan başlatırsınız. Plan bir Approver onayından geçer, ardından gerçek kodunuza karşı bir 'dry-run' çalıştırılıp bir git diff üretilir — hiçbir değişiklik otomatik commit edilmez, diff'i uygulamak her zaman sizin elinizdedir."
            />
            <Step
              number={6}
              title="Rapor Oluştur ve Paylaş"
              location="Scan Sonucu → Rapor / Rapor Merkezi"
              description="Markdown, DOCX veya PDF formatında, yönetici özeti ve en kritik bulguları içeren bir rapor üretip indirebilir veya ekibinizle paylaşabilirsiniz."
            />
          </ol>
        </Section>

        <Section id="ekranlar" title="Ekran Rehberi" icon={ClipboardList}>
          <p className="mb-6">Sol menüdeki her ana bölümün ne işe yaradığı:</p>
          <div className="grid gap-4 sm:grid-cols-2">
            <ScreenCard
              icon={FolderGit2}
              title="Projeler"
              description="Taranan tüm .NET kod tabanlarınızın listesi. Üstteki kartlar toplam/hazır/işleniyor/'tarama bekliyor' sayısını gösterir; hiç taranmamış proje varsa 'Sıradaki adım' bandı çıkar. Her satırda domain, kritiklik, teknoloji yığını, son tarama durumu ile Detay ve Tarama Başlat düğmeleri bulunur."
            />
            <ScreenCard
              icon={ClipboardList}
              title="Proje Detayı"
              description="Bir projeye tıklayınca açılır. Sırasıyla: iş akışı şeridi, Proje Bilgileri (kaynak, kritiklik, teknoloji analizi), Son Tarama Sonucu (risk skoru, gate kararları, önem dağılımı, en önemli bulgular, önceki taramaya göre değişim) ve Scan Geçmişi."
            />
            <ScreenCard
              icon={ScanLine}
              title="Scan Sonucu / Risk Dashboard"
              description="Bir taramanın risk skoru, kategori×severity ısı haritası ve Gate Block durumunda (yalnızca Approver için) bir 'Break-Glass' acil durum geçişi."
            />
            <ScreenCard
              icon={AlertTriangle}
              title="Bulgular"
              description="Severity/Category/Status'a göre filtrelenebilen, sıralanabilen bulgu listesi. Buradan remediation planı başlatılır."
            />
            <ScreenCard
              icon={GitCommitHorizontal}
              title="Remediation Planı"
              description="Bir planın onay durumu (PendingApproval/Approved/Rejected), dry-run sonucu (gerçek bir git diff) ve onay/red aksiyonları."
            />
            <ScreenCard
              icon={ScrollText}
              title="Audit Log"
              description="Sistemdeki her kritik aksiyonun (rol değişikliği, onay/red, Break-Glass, policy değişikliği) değiştirilemez kaydı. Yalnızca Admin/Approver görebilir."
            />
            <ScreenCard
              icon={Sparkles}
              title="AI Geçmişi"
              description="AI destekli özelliklerin (Modernization Roadmap, AI Narrative) denetim kaydı. Gerçek prompt/response metni hiçbir zaman saklanmaz."
            />
            <ScreenCard
              icon={SettingsIcon}
              title="Settings → Users"
              description="Kullanıcı ekleme, rol (Viewer/Reviewer/Approver/Admin) ve aktif/pasif durum yönetimi. Yalnızca Admin erişebilir."
            />
            <ScreenCard
              icon={ShieldCheck}
              title="Settings → Policy"
              description="Hangi kuralların taramalarda çalışacağını yönetir; özel kural paketleri (YAML) içe aktarılabilir. Reviewer yalnızca değişiklik önerebilir, onay bir Admin/Approver'dan gelir."
            />
          </div>
        </Section>

        <Section id="roller" title="Roller ve Yetkiler" icon={UserCog}>
          <p className="mb-4">
            Qodrion&apos;da 4 rol vardır; her biri bir öncekinin yapabildiklerine ek yetkiler kazanır.
          </p>
          <div className="overflow-hidden rounded-xl border">
            <table className="w-full text-sm">
              <thead className="bg-muted/50 text-left text-xs font-semibold tracking-wide text-muted-foreground uppercase">
                <tr>
                  <th className="px-4 py-2.5">Rol</th>
                  <th className="px-4 py-2.5">Yapabildikleri</th>
                </tr>
              </thead>
              <tbody className="divide-y">
                <tr>
                  <td className="px-4 py-3 font-medium">Viewer</td>
                  <td className="px-4 py-3 text-muted-foreground">Yalnızca görüntüler — proje/scan/bulgu ekleyemez.</td>
                </tr>
                <tr>
                  <td className="px-4 py-3 font-medium">Reviewer</td>
                  <td className="px-4 py-3 text-muted-foreground">
                    Proje ekler, tarama başlatır, bulguları incelemeye alır, policy değişikliği
                    önerebilir (onay bekler).
                  </td>
                </tr>
                <tr>
                  <td className="px-4 py-3 font-medium">Approver</td>
                  <td className="px-4 py-3 text-muted-foreground">
                    Bulgu kabul/susturma kararı verir, remediation planlarını onaylar/reddeder,
                    Audit Log&apos;u görür, Break-Glass override yapabilir.
                  </td>
                </tr>
                <tr>
                  <td className="px-4 py-3 font-medium">Admin</td>
                  <td className="px-4 py-3 text-muted-foreground">
                    Kullanıcı yönetimi, policy kurallarını doğrudan değiştirme, retention/AI
                    sağlayıcı ayarları dahil tüm Settings sekmeleri. Onay, risk kabulü ve
                    Break-Glass yetkisi yoktur (yalnızca Approver).
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </Section>

        <Section id="sss" title="Sık Sorulan Sorular" icon={Lock}>
          <div className="space-y-5">
            <Faq
              icon={Lock}
              question="Kaynak kodum Qodrion dışına çıkıyor mu?"
              answer="Hayır. Gerçek dosya yolu ve kod içeriği hiçbir zaman veritabanına veya dış bir servise gönderilmez. Yalnızca bulgu metadata'sı (kural/dosya adı/satır numarası) saklanır. AI özellikleri de yalnızca bu redakte edilmiş metadata'yı kullanır."
            />
            <Faq
              icon={ClipboardList}
              question="Projem 'Hazır' görünüyor ama hiç bulgu yok, neden?"
              answer="'Hazır', yalnızca projenin tanındığını (teknoloji analizi bitti) ve taranabileceğini söyler. Bulgular ve risk skoru ancak 'Tarama Başlat' ile ilk tarama yapıldıktan sonra oluşur."
            />
            <Faq
              icon={Lock}
              question="Oturum süresi dolarsa ne olur?"
              answer="Süre dolmadan yaklaşık 2 dakika önce 'Oturumunuz sona eriyor' penceresi açılır: 'Oturumu uzat' ile devam edebilirsiniz. Yanıt vermezseniz süre dolunca oturum kapanır ve giriş ekranına yönlendirilirsiniz."
            />
            <Faq
              icon={CheckCircle2}
              question="Bir bulguyu yanlış pozitif olarak işaretlersem ne olur?"
              answer="Bulgu durumunu (Open → InReview → AcceptedRisk/Suppressed/FalsePositive) değiştirebilirsiniz; AcceptedRisk ve Suppressed için bir gerekçe ve son kullanma tarihi zorunludur. Süre dolunca bulgu otomatik olarak 'Reopened' durumuna döner."
            />
            <Faq
              icon={GitCommitHorizontal}
              question="Remediation planı kodumu otomatik değiştirir mi?"
              answer="Hayır. Dry-run yalnızca bir diff METNİ üretir; gerçek bir git branch/commit/push asla yapılmaz. Diff'i uygulamak tamamen size kalmış, manuel bir karardır."
            />
            <Faq
              icon={FileText}
              question="Hangi rapor formatlarını indirebilirim?"
              answer="Markdown, DOCX (Word) ve PDF. Markdown ve PDF ekranda önizlenebilir; tüm formatlar indirilebilir."
            />
          </div>
        </Section>
      </div>
    </div>
  );
}

function Section({
  id,
  title,
  icon: Icon,
  children,
}: {
  id: string;
  title: string;
  icon: LucideIcon;
  children: React.ReactNode;
}) {
  return (
    <section id={id} className="scroll-mt-10">
      <div className="mb-4 flex items-center gap-2.5">
        <div className="flex size-8 items-center justify-center rounded-lg bg-primary/10 text-primary">
          <Icon className="size-4" />
        </div>
        <h2 className="text-lg font-semibold tracking-tight">{title}</h2>
      </div>
      <div className="space-y-3 text-sm leading-relaxed text-muted-foreground [&_strong]:font-semibold [&_strong]:text-foreground">
        {children}
      </div>
    </section>
  );
}

function Step({
  number,
  title,
  location,
  description,
}: {
  number: number;
  title: string;
  location: string;
  description: string;
}) {
  return (
    <li className="flex gap-4">
      <div className="flex size-8 shrink-0 items-center justify-center rounded-full bg-gradient-to-br from-primary to-indigo-600 text-sm font-semibold text-primary-foreground shadow-sm">
        {number}
      </div>
      <div className="min-w-0 flex-1 border-b pb-6 last:border-0 last:pb-0">
        <p className="font-semibold text-foreground">{title}</p>
        <p className="mb-1.5 font-mono text-xs text-primary">{location}</p>
        <p>{description}</p>
      </div>
    </li>
  );
}

function ScreenCard({
  icon: Icon,
  title,
  description,
  className,
}: {
  icon: LucideIcon;
  title: string;
  description: string;
  className?: string;
}) {
  return (
    <Card className={cn("gap-2 px-4 py-4", className)}>
      <CardContent className="space-y-1.5 px-0">
        <div className="flex items-center gap-2">
          <div className="flex size-7 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
            <Icon className="size-3.5" />
          </div>
          <p className="font-semibold text-foreground">{title}</p>
        </div>
        <p className="text-sm text-muted-foreground">{description}</p>
      </CardContent>
    </Card>
  );
}

function Faq({ icon: Icon, question, answer }: { icon: LucideIcon; question: string; answer: string }) {
  return (
    <div className="flex gap-3">
      <div className="mt-0.5 flex size-7 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
        <Icon className="size-3.5" />
      </div>
      <div>
        <p className="font-semibold text-foreground">{question}</p>
        <p>{answer}</p>
      </div>
    </div>
  );
}
