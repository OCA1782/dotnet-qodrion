import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";

import { deleteProject, getProject, listProjects, updateProject, updateProjectStatus } from "@/lib/api";
import { forgetProjectPath } from "@/lib/project-source";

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

export function useDeleteProject() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => deleteProject(id),
    onSuccess: (result, id) => {
      if (!result.ok) return;
      forgetProjectPath(id);
      queryClient.removeQueries({ queryKey: ["project", id] });
      queryClient.removeQueries({ queryKey: ["project-scans", id] });
      queryClient.invalidateQueries({ queryKey: ["projects"] });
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
