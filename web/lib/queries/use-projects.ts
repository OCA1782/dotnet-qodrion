import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { getProject, listProjects, updateProject, updateProjectStatus } from "@/lib/api";

export function useProjects() {
  return useQuery({
    queryKey: ["projects"],
    queryFn: listProjects,
    refetchInterval: (query) =>
      query.state.data?.ok && query.state.data.data?.some((p) => !p.techStackJson) ? 3000 : false,
  });
}

export function useProject(id: string) {
  return useQuery({
    queryKey: ["project", id],
    queryFn: () => getProject(id),
    // Teknoloji analizi arka planda biter; hazır olana kadar sayfa kendiliğinden güncellensin.
    refetchInterval: (query) => (query.state.data?.ok && !query.state.data.data?.techStackJson ? 3000 : false),
  });
}

export function useUpdateProject() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({
      id,
      ...input
    }: {
      id: string;
      name: string;
      domain: string;
      criticality: string;
      ignoreRules: string[];
    }) => updateProject(id, input),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["projects"] });
      queryClient.invalidateQueries({ queryKey: ["project"] });
    },
  });
}

export function useUpdateProjectStatus() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ id, status }: { id: string; status: string }) => updateProjectStatus(id, status),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ["projects"] });
      queryClient.invalidateQueries({ queryKey: ["project"] });
    },
  });
}
