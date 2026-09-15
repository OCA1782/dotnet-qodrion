import { useQuery } from "@tanstack/react-query";

import { getMe } from "@/lib/api";

/**
 * `GET /api/me`'yi TanStack Query ile sarar. Dönen `data.data`, gerçek
 * kullanıcı bilgisidir (rol dahil) — yalnızca UI görünürlüğü (buton
 * gizleme/gösterme) için kullanılır, bir güvenlik sınırı DEĞİLDİR;
 * gerçek yetkilendirme her zaman backend'in `RequireAuthorization`
 * policy'leri tarafından uygulanır (bkz. QODR-0060 mimari kararı).
 */
export function useCurrentUser() {
  return useQuery({
    queryKey: ["me"],
    queryFn: getMe,
  });
}
