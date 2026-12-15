using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Identity.Infrastructure.Data.Migrations;

[DbContext(typeof(IdentityDbContext))]
[Migration("20261215010000_AddCanonicalCommunityMembership")]
public sealed class AddCanonicalCommunityMembership : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$
        BEGIN
          IF EXISTS (
            SELECT 1 FROM volunteer_profile p
            JOIN app_user u ON u.user_id = p.volunteer_user_id
            JOIN role r ON r.role_id = u.role_id
            WHERE r.role_code IN ('ADMIN', 'PARISH') AND p.community_id IS NOT NULL
          ) THEN
            RAISE EXCEPTION 'Canonical membership migration blocked: ADMIN/PARISH volunteer profiles have community membership. Reconcile these accounts explicitly before retrying; no membership was moved.';
          END IF;
        END $$;
        ALTER TABLE app_user ADD COLUMN community_id uuid NULL;
        UPDATE app_user u SET community_id = p.community_id
          FROM volunteer_profile p WHERE p.volunteer_user_id = u.user_id;
        ALTER TABLE volunteer_profile ALTER COLUMN community_id DROP NOT NULL;
        CREATE INDEX ix_app_user_parish_community ON app_user(parish_id, community_id);
        INSERT INTO role (role_id, role_code, role_name, role_description)
          VALUES ('be2c0110-6283-42d1-b754-44a177452a37', 'COMMUNITY', 'Community Coordinator', 'Manages community personnel')
          ON CONFLICT (role_code) DO NOTHING;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$
        BEGIN
          IF EXISTS (SELECT 1 FROM volunteer_profile WHERE community_id IS NULL) THEN
            RAISE EXCEPTION 'Canonical membership rollback blocked: null-community profiles cannot fit the previous schema. Preserve and reconcile profile data explicitly before retrying.';
          END IF;
          IF EXISTS (
            SELECT 1 FROM app_user u JOIN role r ON r.role_id = u.role_id
            WHERE r.role_code = 'COMMUNITY'
          ) THEN
            RAISE EXCEPTION 'Canonical membership rollback blocked: COMMUNITY users exist. Reconcile their roles and membership explicitly before retrying.';
          END IF;
        END $$;
        ALTER TABLE volunteer_profile ALTER COLUMN community_id SET NOT NULL;
        DROP INDEX ix_app_user_parish_community;
        ALTER TABLE app_user DROP COLUMN community_id;
        DELETE FROM role WHERE role_code = 'COMMUNITY'
          AND NOT EXISTS (SELECT 1 FROM app_user WHERE app_user.role_id = role.role_id);
        """);
}
