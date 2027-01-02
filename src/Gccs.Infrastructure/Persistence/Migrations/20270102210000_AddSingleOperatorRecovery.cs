using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

[DbContext(typeof(GccsDbContext))]
[Migration("20270102210000_AddSingleOperatorRecovery")]
public sealed class AddSingleOperatorRecovery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "single_owner_events", schema: "gccs",
            columns: table => new
            {
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                step = table.Column<int>(type: "integer", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                workforce_directory_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_directory_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                single_operator_binding = table.Column<string>(type: "character varying(64)", nullable: false),
                confirmation_nonce = table.Column<string>(type: "character varying(64)", nullable: true),
                actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("single_owner_events_pkey", x => new { x.case_id, x.step });
                table.ForeignKey("single_owner_membership_fk", x => new { x.tenant_id, x.membership_id },
                    principalSchema: "gccs", principalTable: "tenant_memberships", principalColumns: new[] { "tenant_id", "id" });
                table.ForeignKey("single_owner_owner_fk", x => x.owner_id,
                    principalSchema: "gccs", principalTable: "users", principalColumn: "id");
                table.CheckConstraint("single_owner_distinct", "workforce_directory_id <> customer_directory_id AND owner_id <> customer_id");
                table.CheckConstraint("single_owner_actor", """
                    single_operator_binding ~ '^[0-9A-F]{64}$' AND (
                        (step = 2 AND actor_id = customer_id AND confirmation_nonce IS NOT NULL AND confirmation_nonce ~ '^[0-9A-F]{64}$')
                        OR (step IN (1,3,4) AND actor_id = owner_id AND confirmation_nonce IS NULL))
                    """);
            });

        migrationBuilder.CreateTable(
            name: "identity_link_notice_receipts", schema: "gccs",
            columns: table => new
            {
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                step = table.Column<int>(type: "integer", nullable: false),
                accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("identity_link_notice_receipts_pkey", x => new { x.case_id, x.step });
                table.ForeignKey("identity_link_notice_event_fk", x => new { x.case_id, x.step },
                    principalSchema: "gccs", principalTable: "single_owner_events", principalColumns: new[] { "case_id", "step" });
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Retain recovery events and notice receipts during rollback.");
}
