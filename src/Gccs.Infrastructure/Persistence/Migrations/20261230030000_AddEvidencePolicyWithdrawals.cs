using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

// Only the original requester may withdraw. The immutable request supplies tenant and actor.
[DbContext(typeof(GccsDbContext))]
[Migration("20261230030000_AddEvidencePolicyWithdrawals")]
public sealed class AddEvidencePolicyWithdrawals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "evidence_policy_withdrawals", schema: "gccs",
            columns: table => new
            {
                request_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("evidence_policy_withdrawals_pkey", x => x.request_id);
                table.ForeignKey("fk_withdrawal_request", x => x.request_id,
                    principalSchema: "gccs", principalTable: "evidence_policy_actions", principalColumn: "id");
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Preserve the withdrawal journal and disable administration on rollback.");
}
