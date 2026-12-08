import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import {
  getAiProviderConfig,
  listAiProviderModels,
  removeAiProviderConfig,
  testAiProviderConfig,
  updateAiProviderConfig,
} from "@/lib/api";

export function useListAiProviderModels() {
  return useMutation({
    mutationFn: (input: { provider: string; apiKey?: string }) => listAiProviderModels(input),
  });
}

export function useTestAiProviderConfig() {
  return useMutation({
    mutationFn: (input: { provider?: string; apiKey?: string; model?: string }) => testAiProviderConfig(input),
  });
}

export function useAiProviderConfig() {
  return useQuery({
    queryKey: ["ai-provider-config"],
    queryFn: getAiProviderConfig,
  });
}

export function useUpdateAiProviderConfig() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: { provider: string; apiKey: string; model: string }) => updateAiProviderConfig(input),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["ai-provider-config"] }),
  });
}

export function useRemoveAiProviderConfig() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => removeAiProviderConfig(),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["ai-provider-config"] }),
  });
}
