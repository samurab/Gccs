using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gccs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerHeldReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_tenant_memberships_tenant_id_id",
                schema: "gccs",
                table: "tenant_memberships",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_contract_clauses_contract_id_id",
                schema: "gccs",
                table: "contract_clauses",
                columns: new[] { "contract_id", "id" });

            migrationBuilder.CreateTable(
                name: "external_references",
                schema: "gccs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contract_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contract_clause_id = table.Column<Guid>(type: "uuid", nullable: false),
                    obligation_id = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    custodian_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reviewer_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    due_at = table.Column<DateOnly>(type: "date", nullable: true),
                    policy_binding = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_references", x => x.id);
                    table.CheckConstraint("ck_external_reference_binding", "policy_binding ~ '^[A-F0-9]{64}$'");
                    table.CheckConstraint("ck_external_reference_code", "code <> id AND code::text ~ '^[a-f0-9]{8}-[a-f0-9]{4}-4[a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}$'");
                    table.CheckConstraint("ck_external_reference_outcome", "outcome IS NULL OR outcome IN ('Reviewed','NeedsAttention','UnableToReview')");
                    table.CheckConstraint("ck_external_reference_people", "custodian_membership_id <> reviewer_membership_id");
                    table.CheckConstraint("ck_external_reference_revision", "revision > 0");
                    table.CheckConstraint("ck_external_reference_state", "state IN ('PendingMapping','MappingConfirmed','Reviewed','NeedsAttention','UnableToReview','Retired')");
                    table.ForeignKey(
                        name: "FK_external_references_contract_clause_obligations_contract_cl~",
                        columns: x => new { x.contract_clause_id, x.obligation_id },
                        principalSchema: "gccs",
                        principalTable: "contract_clause_obligations",
                        principalColumns: new[] { "contract_clause_id", "obligation_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_external_references_contract_clauses_contract_id_contract_c~",
                        columns: x => new { x.contract_id, x.contract_clause_id },
                        principalSchema: "gccs",
                        principalTable: "contract_clauses",
                        principalColumns: new[] { "contract_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_external_references_contracts_tenant_id_contract_id",
                        columns: x => new { x.tenant_id, x.contract_id },
                        principalSchema: "gccs",
                        principalTable: "contracts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_external_references_tenant_memberships_tenant_id_custodian_~",
                        columns: x => new { x.tenant_id, x.custodian_membership_id },
                        principalSchema: "gccs",
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_external_references_tenant_memberships_tenant_id_reviewer_m~",
                        columns: x => new { x.tenant_id, x.reviewer_membership_id },
                        principalSchema: "gccs",
                        principalTable: "tenant_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_external_references_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "gccs",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_external_references_code",
                schema: "gccs",
                table: "external_references",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_references_contract_clause_id_obligation_id",
                schema: "gccs",
                table: "external_references",
                columns: new[] { "contract_clause_id", "obligation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_external_references_contract_id_contract_clause_id",
                schema: "gccs",
                table: "external_references",
                columns: new[] { "contract_id", "contract_clause_id" });

            migrationBuilder.CreateIndex(
                name: "IX_external_references_tenant_id_contract_clause_id_obligation~",
                schema: "gccs",
                table: "external_references",
                columns: new[] { "tenant_id", "contract_clause_id", "obligation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_external_references_tenant_id_contract_id",
                schema: "gccs",
                table: "external_references",
                columns: new[] { "tenant_id", "contract_id" });

            migrationBuilder.CreateIndex(
                name: "IX_external_references_tenant_id_custodian_membership_id",
                schema: "gccs",
                table: "external_references",
                columns: new[] { "tenant_id", "custodian_membership_id" });

            migrationBuilder.CreateIndex(
                name: "IX_external_references_tenant_id_request_id",
                schema: "gccs",
                table: "external_references",
                columns: new[] { "tenant_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_references_tenant_id_reviewer_membership_id",
                schema: "gccs",
                table: "external_references",
                columns: new[] { "tenant_id", "reviewer_membership_id" });

            // Operator-only snapshots. Keep the raw JSON so duplicate keys fail strict validation.
            migrationBuilder.Sql("""
                CREATE TABLE gccs.external_reference_policies (
                    sequence bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    tenant_id uuid NULL REFERENCES gccs.tenants(id) ON DELETE RESTRICT,
                    payload text NOT NULL
                );
                CREATE INDEX ix_external_reference_policies_scope
                    ON gccs.external_reference_policies (tenant_id, sequence DESC);

                CREATE FUNCTION gccs.protect_external_reference_history() RETURNS trigger
                LANGUAGE plpgsql AS $body$
                BEGIN
                    RAISE EXCEPTION 'External reference history is immutable';
                END;
                $body$;
                CREATE TRIGGER protect_external_reference_policies
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON gccs.external_reference_policies
                    FOR EACH STATEMENT EXECUTE FUNCTION gccs.protect_external_reference_history();
                CREATE TRIGGER preserve_external_references
                    BEFORE DELETE OR TRUNCATE ON gccs.external_references
                    FOR EACH STATEMENT EXECUTE FUNCTION gccs.protect_external_reference_history();
                CREATE TRIGGER preserve_external_reference_identity
                    BEFORE UPDATE OF id, tenant_id, contract_id, contract_clause_id, obligation_id, code,
                        custodian_membership_id, reviewer_membership_id, created_at, created_by, request_id
                    ON gccs.external_references
                    FOR EACH ROW EXECUTE FUNCTION gccs.protect_external_reference_history();
                CREATE TRIGGER preserve_retired_external_reference
                    BEFORE UPDATE ON gccs.external_references
                    FOR EACH ROW WHEN (OLD.state = 'Retired' OR NEW.revision <> OLD.revision + 1)
                    EXECUTE FUNCTION gccs.protect_external_reference_history();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                LOCK TABLE gccs.external_reference_policies, gccs.external_references IN ACCESS EXCLUSIVE MODE;
                DO $body$
                BEGIN
                    IF EXISTS (SELECT FROM gccs.external_reference_policies)
                        OR EXISTS (SELECT FROM gccs.external_references) THEN
                        RAISE EXCEPTION 'Cannot downgrade populated external reference tables';
                    END IF;
                END;
                $body$;
                DROP TABLE gccs.external_reference_policies;
                """);

            migrationBuilder.DropTable(
                name: "external_references",
                schema: "gccs");

            migrationBuilder.Sql("DROP FUNCTION gccs.protect_external_reference_history();");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_tenant_memberships_tenant_id_id",
                schema: "gccs",
                table: "tenant_memberships");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_contract_clauses_contract_id_id",
                schema: "gccs",
                table: "contract_clauses");
        }
    }
}
