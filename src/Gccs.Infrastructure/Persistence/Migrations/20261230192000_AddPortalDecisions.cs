using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

[DbContext(typeof(GccsDbContext))]
[Migration("20261230192000_AddPortalDecisions")]
public sealed class AddPortalDecisions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "portal_decisions", schema: "gccs",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                policy_sequence = table.Column<long>(type: "bigint", nullable: false),
                actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                action = table.Column<string>(type: "text", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                page = table.Column<string>(type: "text", nullable: true),
                request_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("portal_decisions_pkey", x => x.id);
                table.UniqueConstraint("portal_decisions_request_id_key", x => x.request_id);
                table.UniqueConstraint("portal_decisions_tenant_id_policy_sequence_id_key",
                    x => new { x.tenant_id, x.policy_sequence, x.id });
                table.ForeignKey("portal_decisions_policy_sequence_fkey", x => x.policy_sequence,
                    principalSchema: "gccs", principalTable: "external_reference_policies", principalColumn: "sequence");
                table.ForeignKey("portal_decisions_tenant_id_policy_sequence_request_id_fkey",
                    x => new { x.tenant_id, x.policy_sequence, x.request_id },
                    principalSchema: "gccs", principalTable: "portal_decisions",
                    principalColumns: new[] { "tenant_id", "policy_sequence", "id" });
                table.ForeignKey("portal_decisions_tenant_id_membership_id_fkey",
                    x => new { x.tenant_id, x.membership_id },
                    principalSchema: "gccs", principalTable: "tenant_memberships", principalColumns: new[] { "tenant_id", "id" });
                table.CheckConstraint("portal_decisions_action_check",
                    "action IN ('PortalRequested','PortalApproved','PortalWithdrawn','PortalRejected')");
                table.CheckConstraint("portal_decisions_check", "(action='PortalRequested') = (page IS NOT NULL)");
                table.CheckConstraint("portal_decisions_check1", "(action='PortalRequested') = (request_id IS NULL)");
                table.CheckConstraint("portal_decisions_page_check",
                    "page IS NULL OR page COLLATE \"C\" ~ '^/sites/[A-Za-z0-9][A-Za-z0-9_-]{0,63}/SitePages/[A-Za-z0-9][A-Za-z0-9_-]{0,63}[.]aspx$'");
            });
        migrationBuilder.CreateIndex(name: "ix_portal_decisions_history", schema: "gccs", table: "portal_decisions",
            columns: new[] { "tenant_id", "occurred_at" }, descending: new[] { false, true });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Retain the portal decision journal when rolling back.");
}
