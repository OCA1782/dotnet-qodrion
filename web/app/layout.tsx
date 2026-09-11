import type { Metadata } from "next";
import "./globals.css";

export const metadata: Metadata = {
  title: "Qodrion",
  description: "Software governance for AI-era engineering",
};

export default function RootLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return (
    <html lang="tr">
      <body>{children}</body>
    </html>
  );
}
