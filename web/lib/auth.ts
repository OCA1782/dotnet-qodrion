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

export function clearToken(): void {
  window.localStorage.removeItem(TOKEN_KEY);
  window.sessionStorage.removeItem(TOKEN_KEY);
}
