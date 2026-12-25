using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gccs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ArchiveDuplicateContractDeliverables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "archived_at",
                schema: "gccs",
                table: "contract_deliverables",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "calendar_reminder_task_id",
                schema: "gccs",
                table: "contract_deliverables",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_contract_deliverables_calendar_reminder_task_id",
                schema: "gccs",
                table: "contract_deliverables",
                column: "calendar_reminder_task_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_contract_deliverables_calendar_reminder",
                schema: "gccs",
                table: "contract_deliverables",
                column: "calendar_reminder_task_id",
                principalSchema: "gccs",
                principalTable: "compliance_tasks",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_contract_deliverables_calendar_reminder",
                schema: "gccs",
                table: "contract_deliverables");

            migrationBuilder.DropIndex(
                name: "ix_contract_deliverables_calendar_reminder_task_id",
                schema: "gccs",
                table: "contract_deliverables");

            migrationBuilder.DropColumn(
                name: "calendar_reminder_task_id",
                schema: "gccs",
                table: "contract_deliverables");

            migrationBuilder.DropColumn(
                name: "archived_at",
                schema: "gccs",
                table: "contract_deliverables");
        }
    }
}
