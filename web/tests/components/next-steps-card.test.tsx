import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { NextStepsCard } from "@/components/projects/next-steps-card";

describe("NextStepsCard (yeni proje yönlendirmesi)", () => {
  it("tech stack hazırsa taramaya yönlendirir ve 'Taramayı Başlat' bağlantısını gösterir", () => {
    render(<NextStepsCard projectId="p1" techStackReady canStartScan />);

    expect(screen.getByText("Sıradaki adım: taramayı başlatın")).toBeInTheDocument();
    expect(screen.getByText("Teknoloji analizi tamamlandı")).toBeInTheDocument();
    expect(screen.getByText(/bulgu üretmez/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Taramayı Başlat/ })).toHaveAttribute("href", "/projects/p1/scan/new");
  });

  it("tech stack hazır değilse analizin sürdüğünü söyler", () => {
    render(<NextStepsCard projectId="p1" techStackReady={false} canStartScan />);

    expect(screen.getByText("Teknoloji analizi yapılıyor…")).toBeInTheDocument();
  });

  it("yetkisiz kullanıcıya düğme yerine açıklama gösterir", () => {
    render(<NextStepsCard projectId="p1" techStackReady canStartScan={false} />);

    expect(screen.queryByRole("link", { name: /Taramayı Başlat/ })).not.toBeInTheDocument();
    expect(screen.getByText(/Admin veya Reviewer/)).toBeInTheDocument();
  });
});
