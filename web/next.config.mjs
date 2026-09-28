/** @type {import('next').NextConfig} */
const nextConfig = {
  // QODR-0127 — CSP burada BİLEREK eklenmedi: web, API'ye farklı bir
  // origin'den (port 8080) çapraz-origin çağrı yapıyor; `connect-src`'i
  // API URL'sine göre ayarlamayan bir CSP gerçek işlevselliği kırar.
  async headers() {
    return [
      {
        source: "/:path*",
        headers: [
          { key: "X-Content-Type-Options", value: "nosniff" },
          { key: "X-Frame-Options", value: "DENY" },
          { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
        ],
      },
    ];
  },
};

export default nextConfig;
