"use client";

import { useState } from "react";
import type { FormEvent } from "react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import {
  Dialog,
  DialogContent,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from "@/components/ui/dialog";
import { GuideBanner } from "@/components/ui/guide-banner";
import { InfoHint } from "@/components/ui/info-hint";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import type { UserResponse } from "@/lib/api";

const ROLE_HINT =
  "Viewer: yalnızca görüntüler. Reviewer: proje/scan ekleyebilir, bulguları incelemeye alabilir. Approver: bulgu kabul/susturma ve remediation onay/red yetkisi. Admin: tüm Settings sekmeleri dahil her şeye erişir. Reviewer ve Approver, Settings'te yalnızca Policy sekmesini görür.";
import { useCreateUser, useUpdateUserRole, useUpdateUserStatus, useUsers } from "@/lib/queries/use-users";

const ROLE_OPTIONS = ["Viewer", "Reviewer", "Approver", "Admin"];

export function UsersTab() {
  const usersQuery = useUsers();
  const [dialogOpen, setDialogOpen] = useState(false);

  const users = usersQuery.data?.ok ? (usersQuery.data.data ?? []) : [];

  return (
    <div className="flex flex-col gap-4">
      <GuideBanner>
        <p>
          Bu organizasyondaki tüm kullanıcıları ve rollerini yönetirsiniz. Bir kullanıcıyı silmek
          yerine <strong>Pasif Et</strong> ile devre dışı bırakabilirsiniz (geçmiş kayıtlar/audit
          trail bozulmaz).
        </p>
      </GuideBanner>
      <div className="flex justify-end">
        <Dialog open={dialogOpen} onOpenChange={setDialogOpen}>
          <DialogTrigger asChild>
            <Button size="sm">+ Yeni Kullanıcı</Button>
          </DialogTrigger>
          <DialogContent>
            <CreateUserForm onSuccess={() => setDialogOpen(false)} />
          </DialogContent>
        </Dialog>
      </div>

      {usersQuery.isLoading && <Skeleton className="h-40 w-full" />}

      {usersQuery.data && !usersQuery.data.ok && (
        <Alert variant="destructive">
          <AlertDescription>{usersQuery.data.message ?? "Kullanıcılar yüklenemedi."}</AlertDescription>
        </Alert>
      )}

      {!usersQuery.isLoading && usersQuery.data?.ok && (
        <Card>
          <CardContent className="px-0">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Ad Soyad</TableHead>
                  <TableHead>Kullanıcı Adı</TableHead>
                  <TableHead>
                    <span className="inline-flex items-center gap-1">
                      Rol
                      <InfoHint text={ROLE_HINT} />
                    </span>
                  </TableHead>
                  <TableHead>Durum</TableHead>
                  <TableHead>Oluşturulma</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {users.map((user) => (
                  <UserRow key={user.id} user={user} />
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      )}
    </div>
  );
}

function UserRow({ user }: { user: UserResponse }) {
  const updateRole = useUpdateUserRole();
  const updateStatus = useUpdateUserStatus();
  const [error, setError] = useState<string | null>(null);

  async function handleRoleChange(role: string) {
    setError(null);
    const result = await updateRole.mutateAsync({ id: user.id, role });
    if (!result.ok) {
      setError(result.message ?? "Rol güncellenemedi.");
    }
  }

  async function handleStatusToggle() {
    setError(null);
    const nextStatus = user.status === "Active" ? "Inactive" : "Active";
    const result = await updateStatus.mutateAsync({ id: user.id, status: nextStatus });
    if (!result.ok) {
      setError(result.message ?? "Durum güncellenemedi.");
    }
  }

  return (
    <TableRow>
      <TableCell className="font-medium">{user.displayName}</TableCell>
      <TableCell className="text-sm text-muted-foreground">{user.username}</TableCell>
      <TableCell>
        <Select value={user.role} onValueChange={handleRoleChange}>
          <SelectTrigger className="w-32" size="sm">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {ROLE_OPTIONS.map((role) => (
              <SelectItem key={role} value={role}>
                {role}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </TableCell>
      <TableCell>
        <div className="flex items-center gap-2">
          <Badge variant={user.status === "Active" ? "outline" : "secondary"}>{user.status}</Badge>
          <Button size="sm" variant="outline" onClick={handleStatusToggle} disabled={updateStatus.isPending}>
            {user.status === "Active" ? "Pasif Et" : "Aktif Et"}
          </Button>
        </div>
        {error && <p className="mt-1 text-xs text-destructive">{error}</p>}
      </TableCell>
      <TableCell className="text-sm text-muted-foreground">
        {new Date(user.createdAtUtc).toLocaleDateString("tr-TR")}
      </TableCell>
    </TableRow>
  );
}

function CreateUserForm({ onSuccess }: { onSuccess: () => void }) {
  const createUser = useCreateUser();
  const [displayName, setDisplayName] = useState("");
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [role, setRole] = useState("Viewer");
  const [error, setError] = useState<string | null>(null);

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);

    const result = await createUser.mutateAsync({ displayName, username, password, role });
    if (!result.ok) {
      setError(result.message ?? "Kullanıcı oluşturulamadı.");
      return;
    }

    onSuccess();
  }

  return (
    <form onSubmit={handleSubmit} className="flex flex-col gap-4">
      <DialogHeader>
        <DialogTitle>Yeni Kullanıcı</DialogTitle>
      </DialogHeader>

      <label className="flex flex-col gap-1 text-sm">
        Ad Soyad
        <Input value={displayName} onChange={(e) => setDisplayName(e.target.value)} required />
      </label>
      <label className="flex flex-col gap-1 text-sm">
        Kullanıcı adı
        <Input value={username} onChange={(e) => setUsername(e.target.value)} required />
      </label>
      <label className="flex flex-col gap-1 text-sm">
        Şifre
        <Input type="password" value={password} onChange={(e) => setPassword(e.target.value)} required />
      </label>
      <label className="flex flex-col gap-1 text-sm">
        <span className="inline-flex items-center gap-1">
          Rol
          <InfoHint text={ROLE_HINT} />
        </span>
        <Select value={role} onValueChange={setRole}>
          <SelectTrigger className="w-full">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {ROLE_OPTIONS.map((option) => (
              <SelectItem key={option} value={option}>
                {option}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </label>

      {error && (
        <Alert variant="destructive">
          <AlertDescription>{error}</AlertDescription>
        </Alert>
      )}

      <DialogFooter>
        <Button type="submit" disabled={createUser.isPending}>
          {createUser.isPending ? "Oluşturuluyor..." : "Oluştur"}
        </Button>
      </DialogFooter>
    </form>
  );
}
