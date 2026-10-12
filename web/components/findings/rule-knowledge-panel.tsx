import { BookOpen } from "lucide-react";

import { Badge } from "@/components/ui/badge";
import { InfoHint } from "@/components/ui/info-hint";
import { SimpleMarkdown } from "@/components/ui/simple-markdown";
import { cn } from "@/lib/utils";
import { getRuleKnowledge, type RuleCodeExample, type RuleKnowledge, type RuleRiskFlow } from "@/lib/rule-knowledge-base";

/**
 * QODR-0150 — kullanıcı geri bildirimi: "Kural Bilgisi" alanı çok daha
 * kapsamlı/detaylı olmalı VE görsel akış/diyagram içermeli. Metin
 * ağırlıklı kısımlar (açıklama, kod örnekleri) `SimpleMarkdown` ile,
 * görsel kısımlar (risk akışı, çözüm adımları, standart referansları)
 * ise amaca özel küçük bileşenlerle (bu dosya) render edilir — tek bir
 * dev Markdown string'i yerine, her biri kendi görsel diline sahip
 * ayrı bölümler.
 */
export function RuleKnowledgePanel({ ruleId }: { ruleId: string }) {
  const knowledge = getRuleKnowledge(ruleId);
  if (!knowledge) return null;

  return (
    <section className="flex flex-col gap-4 rounded-md border p-3">
      <h3 className="inline-flex items-center gap-1.5 text-xs font-semibold tracking-wide text-muted-foreground uppercase">
        <BookOpen className="size-3.5" />
        Kural Bilgisi
        <InfoHint text="Bu kural tipi (RuleId) için önceden hazırlanmış, SonarQube tarzı STATİK bir referanstır — aynı RuleId'ye sahip her bulguda birebir aynı içeriği gösterir, AI çağrısı gerektirmez, her zaman kullanılabilir. Kod örnekleri genel/illüstratiftir; Qodrion gerçek kaynak kodunuzu hiçbir zaman işlemediği için bu örnekler sizin gerçek kodunuz değildir. Bu BELİRLİ bulgunun güncel durumuna özel bir analiz için aşağıdaki 'Bu Bulguya Özel Analiz (AI)' bölümüne bakın." />
      </h3>

      <SimpleMarkdown text={buildIntroMarkdown(knowledge)} />

      <RiskFlowDiagram flow={knowledge.riskFlow} />

      <SimpleMarkdown text={buildExampleMarkdown("Kötü Örnek", knowledge.badExample)} />
      <SimpleMarkdown text={buildExampleMarkdown("İyi Örnek", knowledge.goodExample)} />

      <div className="flex flex-col gap-1.5">
        <p className="text-sm font-semibold">Adım Adım Çözüm Planı</p>
        <SolutionSteps steps={knowledge.solutionSteps} />
      </div>

      <SimpleMarkdown text={buildClosingMarkdown(knowledge)} />

      {knowledge.references.length > 0 && (
        <div className="flex flex-col gap-1.5">
          <p className="text-xs font-semibold tracking-wide text-muted-foreground uppercase">İlgili Standartlar</p>
          <div className="flex flex-wrap gap-1.5">
            {knowledge.references.map((ref) => (
              <Badge key={ref} variant="outline" className="font-mono text-[10px] font-normal">
                {ref}
              </Badge>
            ))}
          </div>
        </div>
      )}
    </section>
  );
}

function buildIntroMarkdown(k: RuleKnowledge): string {
  return [
    "## Ne Anlama Geliyor",
    k.whatItMeans,
    "",
    "## Neden Önemli",
    k.whyItMatters,
    "",
    "## Nasıl Tespit Edilir",
    k.howDetected,
    "",
    "## Gerçek Dünya Etkisi",
    k.realWorldImpact,
  ].join("\n");
}

function buildExampleMarkdown(title: string, example: RuleCodeExample): string {
  return [`## ${title}`, "```" + example.lang, example.code, "```"].join("\n");
}

function buildClosingMarkdown(k: RuleKnowledge): string {
  return ["## Doğrulama", k.verification, "", "## Etki ve Geri Alma", `${k.impact} ${k.rollback}`].join("\n");
}

const FLOW_STEPS: { key: keyof RuleRiskFlow; label: string; tint: string }[] = [
  { key: "rootCause", label: "Kök Neden", tint: "border-slate-300 bg-slate-50 text-slate-700 dark:border-slate-700 dark:bg-slate-900/40 dark:text-slate-300" },
  { key: "vulnerability", label: "Zafiyet", tint: "border-amber-300 bg-amber-50 text-amber-800 dark:border-amber-800 dark:bg-amber-950 dark:text-amber-300" },
  { key: "potentialConsequence", label: "Potansiyel Sonuç", tint: "border-destructive/30 bg-destructive/10 text-destructive" },
  { key: "recommendedAction", label: "Önerilen Aksiyon", tint: "border-success/30 bg-success/10 text-success" },
];

function RiskFlowDiagram({ flow }: { flow: RuleRiskFlow }) {
  return (
    <div className="flex flex-col gap-1.5">
      <p className="text-xs font-semibold tracking-wide text-muted-foreground uppercase">Risk Akışı</p>
      <div className="flex flex-col gap-1 sm:flex-row sm:items-center sm:gap-1.5">
        {FLOW_STEPS.map((step, idx) => (
          <FlowStep key={step.key} label={step.label} text={flow[step.key]} tint={step.tint} isLast={idx === FLOW_STEPS.length - 1} />
        ))}
      </div>
    </div>
  );
}

function FlowStep({ label, text, tint, isLast }: { label: string; text: string; tint: string; isLast: boolean }) {
  return (
    <div className="flex flex-1 flex-col items-stretch gap-1 sm:flex-row sm:items-center">
      <div className={cn("flex flex-1 flex-col gap-0.5 rounded-md border p-2.5 text-xs", tint)}>
        <span className="font-semibold tracking-wide uppercase">{label}</span>
        <span>{text}</span>
      </div>
      {!isLast && <FlowArrow />}
    </div>
  );
}

function FlowArrow() {
  return (
    <svg
      aria-hidden
      viewBox="0 0 24 24"
      className="size-4 shrink-0 self-center text-muted-foreground max-sm:rotate-90"
      fill="none"
      stroke="currentColor"
      strokeWidth={2}
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      <path d="M5 12h14" />
      <path d="m13 6 6 6-6 6" />
    </svg>
  );
}

function SolutionSteps({ steps }: { steps: string[] }) {
  return (
    <ol className="flex flex-col gap-2">
      {steps.map((step, idx) => (
        <li key={idx} className="flex gap-2.5 text-sm">
          <span className="flex size-5 shrink-0 items-center justify-center rounded-full bg-primary/15 text-[11px] font-semibold text-primary">
            {idx + 1}
          </span>
          <span className="pt-px">{step}</span>
        </li>
      ))}
    </ol>
  );
}
