import { useQuery } from "@tanstack/react-query";

import { listAuditLogs, type AuditLogFilters } from "@/lib/api";

export function useAuditLogs(filters: AuditLogFilters) {
  return useQuery({
    queryKey: ["audit-logs", filters],
    queryFn: () => listAuditLogs(filters),
  });
}
