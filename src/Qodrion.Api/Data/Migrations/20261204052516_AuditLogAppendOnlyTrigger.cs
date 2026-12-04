using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    /// <remarks>
    /// QODR-0166 — AuditLogs APPEND-ONLY, VERİTABANI SEVİYESİNDE (v6.1 §13). Eskiden yalnızca uygulamadaki
    /// ChangeTracker koruması vardı: ham SQL, başka bir araç veya hatalı bir job kayıtları değiştirip silebilirdi.
    /// Artık UPDATE ve DELETE bir trigger ile reddedilir (SQLSTATE 23001, restrict_violation); INSERT serbesttir.
    /// </remarks>
    public partial class AuditLogAppendOnlyTrigger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION qodrion_audit_log_immutable() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'AuditLogs is append-only: % is not allowed', TG_OP
                        USING ERRCODE = 'restrict_violation';
                END;
                $$ LANGUAGE plpgsql;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_audit_log_immutable
                BEFORE UPDATE OR DELETE ON "AuditLogs"
                FOR EACH ROW EXECUTE FUNCTION qodrion_audit_log_immutable();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS trg_audit_log_immutable ON "AuditLogs";""");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS qodrion_audit_log_immutable();");
        }
    }
}
