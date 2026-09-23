using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGovernanceApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RequiredApprovalCount",
                table: "RemediationPlans",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "RequiredApprovalCount",
                table: "PolicyChangeRequests",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "GovernanceApprovals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    EntityType = table.Column<string>(type: "text", nullable: false),
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApproverUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GovernanceApprovals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GovernanceApprovals_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GovernanceApprovals_EntityType_EntityId_ApproverUserId",
                table: "GovernanceApprovals",
                columns: new[] { "EntityType", "EntityId", "ApproverUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GovernanceApprovals_TenantId",
                table: "GovernanceApprovals",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GovernanceApprovals");

            migrationBuilder.DropColumn(
                name: "RequiredApprovalCount",
                table: "RemediationPlans");

            migrationBuilder.DropColumn(
                name: "RequiredApprovalCount",
                table: "PolicyChangeRequests");
        }
    }
}
