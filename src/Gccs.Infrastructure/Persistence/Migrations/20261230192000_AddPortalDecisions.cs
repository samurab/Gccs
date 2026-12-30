using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

[DbContext(typeof(GccsDbContext))]
[Migration("20261230192000_AddPortalDecisions")]
public sealed class AddPortalDecisions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE gccs.portal_decisions (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            policy_sequence bigint NOT NULL REFERENCES gccs.external_reference_policies(sequence),
            actor_id uuid NOT NULL,
            membership_id uuid NOT NULL,
            action text NOT NULL CHECK (action IN ('PortalRequested','PortalApproved','PortalWithdrawn','PortalRejected')),
            occurred_at timestamptz NOT NULL,
            page text,
            request_id uuid UNIQUE,
            UNIQUE (tenant_id, policy_sequence, id),
            FOREIGN KEY (tenant_id, policy_sequence, request_id)
                REFERENCES gccs.portal_decisions(tenant_id, policy_sequence, id),
            FOREIGN KEY (tenant_id, membership_id) REFERENCES gccs.tenant_memberships(tenant_id,id),
            CHECK ((action='PortalRequested') = (page IS NOT NULL)),
            CHECK ((action='PortalRequested') = (request_id IS NULL)),
            CHECK (page IS NULL OR page COLLATE "C" ~ '^/sites/[A-Za-z0-9][A-Za-z0-9_-]{0,63}/SitePages/[A-Za-z0-9][A-Za-z0-9_-]{0,63}[.]aspx$')
        );
        CREATE INDEX ix_portal_decisions_history ON gccs.portal_decisions(tenant_id, occurred_at DESC);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Retain the portal decision journal when rolling back.");
}
