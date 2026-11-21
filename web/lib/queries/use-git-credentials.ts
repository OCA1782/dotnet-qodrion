import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { createGitCredential, deleteGitCredential, listGitCredentials } from "@/lib/api";

export function useGitCredentials() {
  return useQuery({
    queryKey: ["git-credentials"],
    queryFn: listGitCredentials,
  });
}

export function useCreateGitCredential() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: { name: string; provider: string; host: string; username?: string; token: string }) =>
      createGitCredential(input),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["git-credentials"] }),
  });
}

export function useDeleteGitCredential() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => deleteGitCredential(id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["git-credentials"] }),
  });
}
