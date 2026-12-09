using Microsoft.EntityFrameworkCore.Migrations;

namespace LiftArena.SharedKernel.Persistence;

/// <summary>Database role names shared by the app and its migrations.</summary>
public static class DatabaseRoles
{
    /// <summary>
    /// The role the API and worker connect as: read/write data only, subject to row-level security. Tables are owned by
    /// the migrations role, which bypasses RLS (Postgres doesn't apply RLS to a table's owner unless forced).
    /// </summary>
    public const string App = "liftarena_app";
}

/// <summary>Helpers for module migrations, so every policy is a visible line in a migration, not a hidden convention.</summary>
public static class TenantMigrations
{
    /// <summary>Lets the app role use the schema's tables, including tables created by later migrations.</summary>
    public static void GrantAppAccess(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"""
            GRANT USAGE ON SCHEMA {schema} TO {DatabaseRoles.App};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA {schema} TO {DatabaseRoles.App};
            ALTER DEFAULT PRIVILEGES IN SCHEMA {schema} GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {DatabaseRoles.App};
            """);
    }

    public static void RevokeAppAccess(this MigrationBuilder migrationBuilder, string schema)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"""
            ALTER DEFAULT PRIVILEGES IN SCHEMA {schema} REVOKE SELECT, INSERT, UPDATE, DELETE ON TABLES FROM {DatabaseRoles.App};
            REVOKE SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA {schema} FROM {DatabaseRoles.App};
            REVOKE USAGE ON SCHEMA {schema} FROM {DatabaseRoles.App};
            """);
    }

    /// <summary>
    /// Row-level security on a tenant table: rows are visible and writable only when gym_id equals the session's
    /// app.current_gym_id (set by TenantConnectionInterceptor). Unset or '' matches nothing.
    /// </summary>
    public static void EnableTenantIsolation(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        const string currentGym = "nullif(current_setting('app.current_gym_id', true), '')::uuid";
        migrationBuilder.Sql($"""
            ALTER TABLE {schema}.{table} ENABLE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON {schema}.{table}
                USING (gym_id = {currentGym})
                WITH CHECK (gym_id = {currentGym});
            """);
    }

    /// <summary>The current user from the connection (app.current_user_id); '' or unset means nobody.</summary>
    public const string CurrentUser = "nullif(current_setting('app.current_user_id', true), '')::uuid";

    /// <summary>
    /// A second, read-only policy next to tenant isolation: rows matching <paramref name="ownRowCondition"/> (e.g.
    /// "user_id = " + <see cref="CurrentUser"/>) are readable without a gym selected. Postgres combines permissive
    /// policies with OR, so writes stay gym-scoped and nobody reads anyone else's rows.
    /// </summary>
    public static void AllowReadingOwnRows(this MigrationBuilder migrationBuilder, string schema, string table, string ownRowCondition)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"CREATE POLICY own_rows ON {schema}.{table} FOR SELECT USING ({ownRowCondition});");
    }

    /// <summary>
    /// A read-only policy for data that is public anyway (a gym's locations and branding are on its public page), so
    /// gym search can read them across gyms. Writes stay gym-scoped (tenant isolation); every other table stays fully
    /// isolated. EF's tenant query filter still applies unless a query skips it on purpose.
    /// </summary>
    public static void AllowPublicRead(this MigrationBuilder migrationBuilder, string schema, string table, string condition = "true")
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"CREATE POLICY public_read ON {schema}.{table} FOR SELECT USING ({condition});");
    }

    public static void DisallowPublicRead(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"DROP POLICY IF EXISTS public_read ON {schema}.{table};");
    }

    public static void DisallowReadingOwnRows(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"DROP POLICY IF EXISTS own_rows ON {schema}.{table};");
    }

    public static void DisableTenantIsolation(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql($"""
            DROP POLICY IF EXISTS tenant_isolation ON {schema}.{table};
            ALTER TABLE {schema}.{table} DISABLE ROW LEVEL SECURITY;
            """);
    }
}
