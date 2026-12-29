using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

// SQL-only journal. The protection installer owns the restricted writer.
[DbContext(typeof(GccsDbContext))]
[Migration("20261229230000_AddEvidencePolicyActions")]
public sealed class AddEvidencePolicyActions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "evidence_policy_actions", schema: "gccs",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                policy_sequence = table.Column<long>(type: "bigint", nullable: false),
                action = table.Column<string>(type: "text", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                request_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("evidence_policy_actions_pkey", x => x.id);
                table.ForeignKey("fk_policy_action_member", x => new { x.tenant_id, x.membership_id },
                    principalSchema: "gccs", principalTable: "tenant_memberships", principalColumns: ["tenant_id", "id"]);
                table.ForeignKey("fk_policy_action_source", x => x.policy_sequence,
                    principalSchema: "gccs", principalTable: "external_reference_policies", principalColumn: "sequence");
                table.CheckConstraint("ck_policy_action", """
                    action IN ('Requested','Approved','Suspended')
                    AND (action = 'Approved') = (request_id IS NOT NULL)
                    AND (action = 'Suspended') = (expires_at IS NULL)
                    """);
            });
        migrationBuilder.CreateIndex("ix_policy_action_scope", "evidence_policy_actions",
            ["tenant_id", "policy_sequence", "occurred_at"], schema: "gccs");
        migrationBuilder.CreateIndex("uq_policy_action_approval", "evidence_policy_actions",
            "request_id", schema: "gccs", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Preserve the policy journal. Roll back the application and retain the additive schema.");
}
