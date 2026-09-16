import { useQuery } from "@tanstack/react-query";

import { getWindowsAgentStatus } from "@/lib/api";

/** Agent'ın heartbeat aralığıyla (30sn) tutarlı bir polling sıklığı. */
export function useWindowsAgentStatus() {
  return useQuery({
    queryKey: ["windows-agent-status"],
    queryFn: getWindowsAgentStatus,
    refetchInterval: 30000,
  });
}
