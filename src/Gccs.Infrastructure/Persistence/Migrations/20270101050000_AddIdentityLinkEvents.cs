using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

// A journal accessed only via the identity store, like portal_decisions.
[DbContext(typeof(GccsDbContext))]
[Migration("20270101050000_AddIdentityLinkEvents")]
public sealed class AddIdentityLinkEvents : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "identity_link_events", schema: "gccs",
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
                reviewer_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("identity_link_events_pkey", x => new { x.case_id, x.step });
                table.ForeignKey("identity_link_membership_fk", x => new { x.tenant_id, x.membership_id },
                    principalSchema: "gccs", principalTable: "tenant_memberships", principalColumns: new[] { "tenant_id", "id" });
                table.ForeignKey("identity_link_owner_fk", x => x.owner_id,
                    principalSchema: "gccs", principalTable: "users", principalColumn: "id");
                table.CheckConstraint("identity_link_distinct", "workforce_directory_id <> customer_directory_id AND owner_id <> customer_id AND reviewer_id NOT IN (owner_id,customer_id)");
                table.CheckConstraint("identity_link_actor", """
                    (step = 1 AND actor_id = owner_id) OR (step = 2 AND actor_id = customer_id)
                    OR (step = 3 AND actor_id = reviewer_id) OR (step = 4 AND actor_id IN (owner_id, reviewer_id))
                    """);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Retain identity link decisions and audit history during rollback.");
}
