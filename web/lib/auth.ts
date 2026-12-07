const TOKEN_KEY = "qodrion_token";

export function getToken(): string | null {
  if (typeof window === "undefined") {
    return null;
  }
  return window.localStorage.getItem(TOKEN_KEY) ?? window.sessionStorage.getItem(TOKEN_KEY);
}

/**
 * `rememberMe` false (varsayılan) ise token yalnızca `sessionStorage`'a
 * yazılır — tarayıcı/sekme kapatılınca oturum sona erer. `rememberMe`
 * true ise `localStorage`'a yazılır — backend de bu durumda çok daha
 * uzun ömürlü bir token üretir (bkz. `JwtTokenService.CreateToken`).
 */
export function setToken(token: string, rememberMe = false): void {
  if (rememberMe) {
    window.localStorage.setItem(TOKEN_KEY, token);
    window.sessionStorage.removeItem(TOKEN_KEY);
  } else {
    window.sessionStorage.setItem(TOKEN_KEY, token);
    window.localStorage.removeItem(TOKEN_KEY);
  }
}

/** Token "Beni hatırla" ile (localStorage) mı saklanıyor? Oturum uzatılırken aynı depolama korunur. */
export function isTokenRemembered(): boolean {
  return typeof window !== "undefined" && window.localStorage.getItem(TOKEN_KEY) !== null;
}

/** JWT `exp` (ms, epoch); çözülemezse null. İmza doğrulanmaz — yalnızca arayüz zamanlaması içindir. */
export function getTokenExpiryMs(token: string | null): number | null {
  if (!token) return null;
  try {
    const payload = token.split(".")[1];
    const json = atob(payload.replace(/-/g, "+").replace(/_/g, "/"));
    const exp = (JSON.parse(json) as { exp?: unknown }).exp;
    return typeof exp === "number" ? exp * 1000 : null;
  } catch {
    return null;
  }
}

export function clearToken(): void {
  window.localStorage.removeItem(TOKEN_KEY);
  window.sessionStorage.removeItem(TOKEN_KEY);
}
