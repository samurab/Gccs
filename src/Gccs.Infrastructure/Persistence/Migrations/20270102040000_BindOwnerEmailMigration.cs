using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

[DbContext(typeof(GccsDbContext))]
[Migration("20270102040000_BindOwnerEmailMigration")]
public sealed class BindOwnerEmailMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("email_change_binding", "identity_link_events",
            schema: "gccs", type: "character varying(64)", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Retain email migration decisions and audit history during rollback.");
}
