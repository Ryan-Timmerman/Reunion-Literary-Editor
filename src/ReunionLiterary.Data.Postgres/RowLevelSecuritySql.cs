namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// The row-level security setup (A.11) as SQL, applied by the <c>RowLevelSecurity</c> migration. It lives here, in the PostgreSQL
/// project only, so the provider-neutral model stays portable (R-14). Policies read the session identity the app sets on every
/// connection (<c>app.user_id</c>, <c>app.is_admin</c>); without it they match nothing.
/// </summary>
internal static class RowLevelSecuritySql
{
    /// <summary>Tables with a <c>UniverseId</c> that Editors write (the content tables).</summary>
    private static readonly string[] EditorTables =
        ["Nodes", "NodeRevisions", "DocumentRevisions", "NodeReferences", "DocumentVersionTags"];

    /// <summary>Tables with a <c>UniverseId</c> that only Managers write.</summary>
    private static readonly string[] ManagerTables = ["UniverseSettings", "TagPalette"];

    /// <summary>The universe's structure: created with the universe, changed only by administrators (F-111).</summary>
    private static readonly string[] StructureTables =
        ["UniverseViews", "NodeTypes", "NodeTypeChildRules", "ReferenceTypes", "ReferenceTypeRules"];

    private const string Readable = "\"UniverseId\" IN (SELECT \"UniverseId\" FROM \"UniverseAccess\" WHERE \"UserId\" = reunion_uid())";

    private const string AtLeastEditor = "\"UniverseId\" IN (SELECT \"UniverseId\" FROM \"UniverseAccess\" WHERE \"UserId\" = reunion_uid() AND \"Role\" >= 2)";

    private const string AtLeastManager = "\"UniverseId\" IN (SELECT \"UniverseId\" FROM \"UniverseAccess\" WHERE \"UserId\" = reunion_uid() AND \"Role\" >= 3)";

    // While a universe is being created its owner has no UniverseAccess row yet (that is written last, in the same transaction),
    // so the Universes row's owner counts too.
    private const string IsCreatingOwner = "\"UniverseId\" IN (SELECT \"Id\" FROM \"Universes\" WHERE \"OwnerUserId\" = reunion_uid())";

    public static string Up()
    {
        var sql = new System.Text.StringBuilder(Functions);

        foreach (var table in EditorTables)
        {
            sql.Append(Enable(table))
                .Append(Policy(table, "read", "SELECT", $"USING ({Readable})"))
                .Append(Policy(table, "insert", "INSERT", $"WITH CHECK ({AtLeastEditor} OR {IsCreatingOwner})"))
                .Append(Policy(table, "update", "UPDATE", $"USING ({AtLeastEditor}) WITH CHECK ({AtLeastEditor})"));
        }

        foreach (var table in ManagerTables)
        {
            sql.Append(Enable(table))
                .Append(Policy(table, "read", "SELECT", $"USING ({Readable})"))
                .Append(Policy(table, "insert", "INSERT", $"WITH CHECK ({AtLeastManager} OR {IsCreatingOwner})"))
                .Append(Policy(table, "update", "UPDATE", $"USING ({AtLeastManager}) WITH CHECK ({AtLeastManager})"));
        }

        foreach (var table in StructureTables)
        {
            sql.Append(Enable(table))
                .Append(Policy(table, "read", "SELECT", $"USING ({Readable})"))
                .Append(Policy(table, "insert", "INSERT", $"WITH CHECK (reunion_is_admin() OR {IsCreatingOwner})"))
                .Append(Policy(table, "update", "UPDATE", "USING (reunion_is_admin()) WITH CHECK (reunion_is_admin())"));
        }

        sql.Append(Tables);
        return sql.ToString();
    }

    public static string Down()
    {
        var tables = EditorTables.Concat(ManagerTables).Concat(StructureTables).Concat(
        [
            "DocumentAutoSaves", "Universes", "UniverseGrants", "UniverseAccess", "Groups", "GroupMemberships", "Invites", "ServerSettings",
            "Users", "UserPreferences", "UniverseTemplates", "UniverseOwnerChanges",
        ]);
        var sql = new System.Text.StringBuilder();
        foreach (var table in tables)
        {
            sql.Append("ALTER TABLE \"").Append(table).Append("\" DISABLE ROW LEVEL SECURITY;\n");
            foreach (var policy in new[] { "read", "insert", "update", "delete", "all" })
            {
                sql.Append("DROP POLICY IF EXISTS rl_").Append(policy).Append(" ON \"").Append(table).Append("\";\n");
            }
        }

        sql.Append("""
            DROP TRIGGER IF EXISTS rl_guard_versioned ON "UniverseGrants";
            DROP TRIGGER IF EXISTS rl_guard_versioned ON "GroupMemberships";
            DROP FUNCTION IF EXISTS reunion_guard_versioned();
            DROP FUNCTION IF EXISTS reunion_group_member_counts();
            DROP FUNCTION IF EXISTS reunion_signed_in();
            DO $conn$ BEGIN
                EXECUTE format('GRANT CONNECT ON DATABASE %I TO PUBLIC', current_database());
            END $conn$;
            DROP FUNCTION IF EXISTS reunion_delete_universe(uuid, text, text, text, text);
            DROP FUNCTION IF EXISTS reunion_explain_groups(uuid, uuid);
            DROP FUNCTION IF EXISTS reunion_recompute_user(uuid);
            DROP FUNCTION IF EXISTS reunion_recompute_everyone();
            DROP FUNCTION IF EXISTS reunion_recompute_group(uuid);
            DROP FUNCTION IF EXISTS reunion_recompute_universes(uuid[]);
            DROP FUNCTION IF EXISTS reunion_recompute_universe(uuid);
            DROP FUNCTION IF EXISTS reunion_lock_key(uuid);
            DROP FUNCTION IF EXISTS reunion_is_group_member(uuid);
            DROP FUNCTION IF EXISTS reunion_is_group_admin(uuid);
            DROP FUNCTION IF EXISTS reunion_is_admin();
            DROP FUNCTION IF EXISTS reunion_uid();
            """);
        return sql.ToString();
    }

    /// <summary>
    /// Tables whose structure-like configuration an administrator reads in every universe (F-111.1, decided in Phase 8 planning):
    /// the structure tables, the tag palette and the settings. Never a content table: content still needs the audited self-grant.
    /// </summary>
    private static readonly string[] AdminReadableTables = [.. StructureTables, "TagPalette", "UniverseSettings"];

    /// <summary>The <c>AdminStructureRead</c> migration: administrators read configuration without access to the universe.</summary>
    public static string AdminStructureReadUp() => ReplaceReadPolicies($"reunion_is_admin() OR {Readable}");

    /// <summary>Puts the read policies back as the <c>RowLevelSecurity</c> migration made them.</summary>
    public static string AdminStructureReadDown() => ReplaceReadPolicies(Readable);

    private static string ReplaceReadPolicies(string condition)
    {
        var sql = new System.Text.StringBuilder();
        foreach (var table in AdminReadableTables)
        {
            sql.Append("DROP POLICY rl_read ON \"").Append(table).Append("\";\n").Append(Policy(table, "read", "SELECT", $"USING ({condition})"));
        }

        return sql.ToString();
    }

    /// <summary>The <c>StructureUsage</c> migration: counts the structure editor needs, which the policies hide from an administrator.</summary>
    public static string StructureUsageUp() => """
        -- How many nodes and links each type has, never their content. The structure editor's confirmations and refusals depend on it,
        -- and an administrator who has no access to a universe can't see its rows (W-03.6), so it runs here and checks for itself.
        CREATE FUNCTION reunion_structure_usage(p_universe uuid)
        RETURNS TABLE (out_kind text, out_id uuid, out_count integer)
        LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
        BEGIN
            IF NOT reunion_is_admin() THEN
                RAISE EXCEPTION 'Only a server administrator can read a universe''s structure usage.' USING ERRCODE = '42501';
            END IF;

            RETURN QUERY
            SELECT 'nodes'::text, n."NodeTypeId", count(*)::integer FROM "Nodes" n WHERE n."UniverseId" = p_universe GROUP BY n."NodeTypeId"
            UNION ALL
            SELECT 'liveNodes'::text, n."NodeTypeId", count(*)::integer FROM "Nodes" n
                JOIN "NodeRevisions" r ON r."NodeId" = n."Id" AND r."ValidTo" IS NULL AND NOT r."IsDeleted"
                WHERE n."UniverseId" = p_universe GROUP BY n."NodeTypeId"
            UNION ALL
            SELECT 'topLevel'::text, n."NodeTypeId", count(*)::integer FROM "Nodes" n
                JOIN "NodeRevisions" r ON r."NodeId" = n."Id" AND r."ValidTo" IS NULL AND NOT r."IsDeleted"
                JOIN "Universes" u ON u."Id" = n."UniverseId" AND r."ParentNodeId" = u."RootNodeId"
                WHERE n."UniverseId" = p_universe GROUP BY n."NodeTypeId"
            UNION ALL
            SELECT 'links'::text, x."ReferenceTypeId", count(*)::integer FROM "NodeReferences" x WHERE x."UniverseId" = p_universe GROUP BY x."ReferenceTypeId"
            UNION ALL
            SELECT 'liveLinks'::text, x."ReferenceTypeId", count(*)::integer FROM "NodeReferences" x
                WHERE x."UniverseId" = p_universe AND x."ValidTo" IS NULL GROUP BY x."ReferenceTypeId";
        END
        $fn$;
        REVOKE EXECUTE ON FUNCTION reunion_structure_usage(uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_structure_usage(uuid) TO reunion_app;
        """;

    public static string StructureUsageDown() => "DROP FUNCTION IF EXISTS reunion_structure_usage(uuid);";

    private static string Enable(string table) => $"ALTER TABLE \"{table}\" ENABLE ROW LEVEL SECURITY;\n";

    private static string Policy(string table, string name, string command, string clause) =>
        $"CREATE POLICY rl_{name} ON \"{table}\" FOR {command} {clause};\n";

    /// <summary>The identity helpers, the recompute of <c>UniverseAccess</c>, and the few operations that must see past the policies.</summary>
    private const string Functions = """
        DO $role$ BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'reunion_app') THEN
                CREATE ROLE reunion_app NOLOGIN;
            END IF;
        END $role$;

        -- The app connects as the database's owner and drops to this role (SET ROLE) so the policies apply to it. A superuser may
        -- do that anyway; an ordinary owner needs the membership.
        GRANT reunion_app TO CURRENT_USER;

        CREATE FUNCTION reunion_uid() RETURNS uuid LANGUAGE sql STABLE AS
            $$ SELECT NULLIF(current_setting('app.user_id', true), '')::uuid $$;

        CREATE FUNCTION reunion_is_admin() RETURNS boolean LANGUAGE sql STABLE AS
            $$ SELECT COALESCE(current_setting('app.is_admin', true), '') = 'true' $$;

        -- A real signed-in user (or the server's own system context, which is an administrator). A circuit with no sign-in has the
        -- empty ID and isn't an administrator, so it reads nothing.
        CREATE FUNCTION reunion_signed_in() RETURNS boolean LANGUAGE sql STABLE AS
            $$ SELECT reunion_uid() IS NOT NULL AND (reunion_uid() <> '00000000-0000-0000-0000-000000000000'::uuid OR reunion_is_admin()) $$;

        -- These two read GroupMemberships past its own policy, which would otherwise call itself.
        CREATE FUNCTION reunion_is_group_admin(p_group uuid) RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS
            $$ SELECT EXISTS (SELECT 1 FROM "GroupMemberships" WHERE "GroupId" = p_group AND "UserId" = reunion_uid() AND "Role" = 1 AND "ValidTo" IS NULL) $$;

        CREATE FUNCTION reunion_is_group_member(p_group uuid) RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS
            $$ SELECT EXISTS (SELECT 1 FROM "GroupMemberships" WHERE "GroupId" = p_group AND "UserId" = reunion_uid() AND "ValidTo" IS NULL) $$;

        -- The universe write lock (A.1): the last 8 bytes of the UUID as .NET's BitConverter.ToInt64 reads them (little endian).
        CREATE FUNCTION reunion_lock_key(p_universe uuid) RETURNS bigint LANGUAGE sql IMMUTABLE AS $$
            SELECT ('x' || string_agg(substr(h, i, 2), '' ORDER BY i DESC))::bit(64)::bigint
            FROM (SELECT right(replace(p_universe::text, '-', ''), 16) AS h) s, generate_series(1, 15, 2) AS i
        $$;

        -- W-03.4 for one universe, as SQL, so UniverseAccess can only be written by the rule and never directly by the app (A.11).
        -- It writes only what the grants, memberships and owner already say, so it adds no privilege: who may change those is
        -- decided by their own policies. Returns what changed. AccessRules (C#) is the reference the tests check it against.
        CREATE FUNCTION reunion_recompute_universe(p_universe uuid)
        RETURNS TABLE (out_universe uuid, out_user uuid, out_old integer, out_new integer)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
        DECLARE
            v_owner uuid;
        BEGIN
            PERFORM pg_advisory_xact_lock(reunion_lock_key(p_universe));
            SELECT "OwnerUserId" INTO v_owner FROM "Universes" WHERE "Id" = p_universe;

            RETURN QUERY
            WITH grants AS (
                SELECT "AudienceType" AS t, "AudienceId" AS a, "Role" AS r
                FROM "UniverseGrants" WHERE "UniverseId" = p_universe AND "ValidTo" IS NULL
            ),
            candidates AS (
                SELECT v_owner AS uid WHERE v_owner IS NOT NULL
                UNION SELECT g.a FROM grants g WHERE g.t = 0
                UNION SELECT m."UserId" FROM "GroupMemberships" m JOIN grants g ON g.t = 1 AND g.a = m."GroupId" WHERE m."ValidTo" IS NULL
                UNION SELECT u."Id" FROM "Users" u WHERE EXISTS (SELECT 1 FROM grants g WHERE g.t = 2 AND g.r > 0)
            ),
            -- A removed account (W-02.6) keeps its Users row for attribution but gets no access, whatever grants say.
            live AS (SELECT c.uid FROM candidates c WHERE c.uid IS NOT NULL
                        AND NOT EXISTS (SELECT 1 FROM "Users" x WHERE x."Id" = c.uid AND x."RetiredAt" IS NOT NULL)),
            computed AS (
                SELECT c.uid,
                    CASE
                        WHEN c.uid = v_owner THEN 4
                        WHEN EXISTS (SELECT 1 FROM grants g WHERE g.t = 0 AND g.a = c.uid)
                            THEN (SELECT g.r FROM grants g WHERE g.t = 0 AND g.a = c.uid)
                        ELSE COALESCE((
                            SELECT max(g.r) FROM grants g
                            WHERE g.r > 0 AND (g.t = 2 OR (g.t = 1 AND EXISTS (
                                SELECT 1 FROM "GroupMemberships" m WHERE m."GroupId" = g.a AND m."UserId" = c.uid AND m."ValidTo" IS NULL)))), 0)
                    END AS role
                FROM live c
            ),
            wanted AS (SELECT uid, role FROM computed WHERE role > 0),
            old AS (SELECT "UserId" AS uid, "Role" AS role FROM "UniverseAccess" WHERE "UniverseId" = p_universe),
            removed AS (
                DELETE FROM "UniverseAccess" ua
                WHERE ua."UniverseId" = p_universe AND NOT EXISTS (SELECT 1 FROM wanted w WHERE w.uid = ua."UserId")
                RETURNING ua."UserId" AS uid, ua."Role" AS role
            ),
            written AS (
                INSERT INTO "UniverseAccess" ("UserId", "UniverseId", "Role")
                SELECT w.uid, p_universe, w.role FROM wanted w
                ON CONFLICT ("UserId", "UniverseId") DO UPDATE SET "Role" = EXCLUDED."Role"
                WHERE "UniverseAccess"."Role" <> EXCLUDED."Role"
                RETURNING "UserId" AS uid, "Role" AS role
            )
            SELECT p_universe, r.uid, r.role, 0 FROM removed r
            UNION ALL
            SELECT p_universe, w.uid, COALESCE(o.role, 0), w.role FROM written w LEFT JOIN old o ON o.uid = w.uid;
        END
        $fn$;

        CREATE FUNCTION reunion_recompute_universes(p_universes uuid[])
        RETURNS TABLE (out_universe uuid, out_user uuid, out_old integer, out_new integer)
        LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
            -- In ID order, so two recomputes that share universes never wait for each other in a circle.
            SELECT r.* FROM (SELECT DISTINCT x FROM unnest(p_universes) AS x ORDER BY x) u, LATERAL reunion_recompute_universe(u.x) r
        $$;

        CREATE FUNCTION reunion_recompute_group(p_group uuid)
        RETURNS TABLE (out_universe uuid, out_user uuid, out_old integer, out_new integer)
        LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
            SELECT * FROM reunion_recompute_universes(ARRAY(
                SELECT "UniverseId" FROM "UniverseGrants" WHERE "AudienceType" = 1 AND "AudienceId" = p_group AND "ValidTo" IS NULL))
        $$;

        CREATE FUNCTION reunion_recompute_everyone()
        RETURNS TABLE (out_universe uuid, out_user uuid, out_old integer, out_new integer)
        LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
            SELECT * FROM reunion_recompute_universes(ARRAY(
                SELECT "UniverseId" FROM "UniverseGrants" WHERE "AudienceType" = 2 AND "ValidTo" IS NULL))
        $$;

        -- Everything one user may have a row in or should now have one in: their rows, what they own, and what is granted to
        -- them, to a group they are in, or to everyone.
        CREATE FUNCTION reunion_recompute_user(p_user uuid)
        RETURNS TABLE (out_universe uuid, out_user uuid, out_old integer, out_new integer)
        LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
            SELECT * FROM reunion_recompute_universes(ARRAY(
                SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = p_user
                UNION SELECT "Id" FROM "Universes" WHERE "OwnerUserId" = p_user
                UNION SELECT g."UniverseId" FROM "UniverseGrants" g
                    WHERE g."ValidTo" IS NULL AND (
                        g."AudienceType" = 2
                        OR (g."AudienceType" = 0 AND g."AudienceId" = p_user)
                        OR (g."AudienceType" = 1 AND g."AudienceId" IN (SELECT "GroupId" FROM "GroupMemberships" WHERE "UserId" = p_user AND "ValidTo" IS NULL)))))
        $$;

        -- The groups a user is in that this universe is shared with, for the access explainer (W-03.7). A Manager of the universe
        -- can't read other people's memberships under the policies, so this answers just for them, only for an administrator or a
        -- Manager or Owner of it, and only about the groups that matter to it (not every group the user is in).
        CREATE FUNCTION reunion_explain_groups(p_universe uuid, p_user uuid)
        RETURNS TABLE (out_group uuid, out_name text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
            SELECT g."Id", g."Name" FROM "GroupMemberships" m JOIN "Groups" g ON g."Id" = m."GroupId"
            WHERE m."UserId" = p_user AND m."ValidTo" IS NULL
              AND EXISTS (SELECT 1 FROM "UniverseGrants" ug
                          WHERE ug."UniverseId" = p_universe AND ug."AudienceType" = 1 AND ug."AudienceId" = g."Id" AND ug."ValidTo" IS NULL)
              AND (reunion_is_admin() OR EXISTS (SELECT 1 FROM "UniverseAccess" ua WHERE ua."UniverseId" = p_universe AND ua."UserId" = reunion_uid() AND ua."Role" >= 3))
        $$;

        -- How many members each of the caller's groups has (all groups for an administrator): a plain member can read only their own
        -- membership under the policies, so counting from the app would always say 1.
        CREATE FUNCTION reunion_group_member_counts()
        RETURNS TABLE (out_group uuid, out_count integer)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
            SELECT m."GroupId", count(*)::integer FROM "GroupMemberships" m
            WHERE m."ValidTo" IS NULL AND (reunion_is_admin() OR reunion_is_group_member(m."GroupId"))
            GROUP BY m."GroupId"
        $$;

        -- The history of grants and memberships is the access audit (W-03.6), so a row can be closed (ValidTo) and a grant can be
        -- marked as an administrator's self-grant, and nothing else about it can change, whatever the policies would allow.
        CREATE FUNCTION reunion_guard_versioned() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF OLD."ValidTo" IS NOT NULL THEN
                RAISE EXCEPTION 'A closed history row can''t be changed.' USING ERRCODE = '42501';
            END IF;

            IF (to_jsonb(NEW) - 'ValidTo' - 'IsAdminSelfGrant') IS DISTINCT FROM (to_jsonb(OLD) - 'ValidTo' - 'IsAdminSelfGrant') THEN
                RAISE EXCEPTION 'Only the end of a history row can be changed.' USING ERRCODE = '42501';
            END IF;

            IF to_jsonb(OLD) ? 'IsAdminSelfGrant' AND (to_jsonb(OLD) -> 'IsAdminSelfGrant') = 'true'::jsonb
               AND (to_jsonb(NEW) -> 'IsAdminSelfGrant') IS DISTINCT FROM 'true'::jsonb THEN
                RAISE EXCEPTION 'An administrator''s self-grant mark can''t be removed.' USING ERRCODE = '42501';
            END IF;

            RETURN NEW;
        END
        $$;

        CREATE TRIGGER rl_guard_versioned BEFORE UPDATE ON "UniverseGrants" FOR EACH ROW EXECUTE FUNCTION reunion_guard_versioned();
        CREATE TRIGGER rl_guard_versioned BEFORE UPDATE ON "GroupMemberships" FOR EACH ROW EXECUTE FUNCTION reunion_guard_versioned();

        -- Deleting a universe (A.4) needs every row of it, which the policies hide from an administrator who has no access to it
        -- (W-03.6), so it runs here and checks for itself that the caller is an administrator.
        CREATE FUNCTION reunion_delete_universe(p_universe uuid, p_filter_key text, p_view_key text, p_selection_prefix text, p_last_universe_key text)
        RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
        BEGIN
            IF NOT reunion_is_admin() THEN
                RAISE EXCEPTION 'Only a server administrator can delete a universe.' USING ERRCODE = '42501';
            END IF;

            PERFORM pg_advisory_xact_lock(reunion_lock_key(p_universe));
            DELETE FROM "DocumentAutoSaves" WHERE "UniverseId" = p_universe;
            DELETE FROM "DocumentVersionTags" WHERE "UniverseId" = p_universe;
            DELETE FROM "NodeReferences" WHERE "UniverseId" = p_universe;
            DELETE FROM "DocumentRevisions" WHERE "UniverseId" = p_universe;
            DELETE FROM "NodeRevisions" WHERE "UniverseId" = p_universe;
            DELETE FROM "Nodes" WHERE "UniverseId" = p_universe;
            DELETE FROM "NodeTypeChildRules" WHERE "UniverseId" = p_universe;
            DELETE FROM "ReferenceTypeRules" WHERE "UniverseId" = p_universe;
            DELETE FROM "NodeTypes" WHERE "UniverseId" = p_universe;
            DELETE FROM "UniverseViews" WHERE "UniverseId" = p_universe;
            DELETE FROM "ReferenceTypes" WHERE "UniverseId" = p_universe;
            DELETE FROM "UniverseSettings" WHERE "UniverseId" = p_universe;
            DELETE FROM "TagPalette" WHERE "UniverseId" = p_universe;
            DELETE FROM "UniverseAccess" WHERE "UniverseId" = p_universe;
            DELETE FROM "UniverseGrants" WHERE "UniverseId" = p_universe;
            DELETE FROM "UserPreferences"
                WHERE "Key" = p_filter_key OR "Key" = p_view_key OR left("Key", length(p_selection_prefix)) = p_selection_prefix
                   OR ("Key" = p_last_universe_key AND "Value" = p_universe::text);
            DELETE FROM "Universes" WHERE "Id" = p_universe;
        END
        $fn$;

        GRANT USAGE ON SCHEMA public TO reunion_app;
        GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO reunion_app;
        ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO reunion_app;

        -- The migration history isn't the app's data (the sign-in tables are revoked when they are migrated, by the Server project).
        DO $hist$ BEGIN
            IF to_regclass('public."__EFMigrationsHistory"') IS NOT NULL THEN
                REVOKE ALL ON TABLE "__EFMigrationsHistory" FROM reunion_app;
            END IF;
        END $hist$;

        -- Only the app's role calls these. They run with the owner's rights, so nobody else may.
        DO $exec$ DECLARE f regprocedure; BEGIN
            FOR f IN SELECT p.oid::regprocedure FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                     WHERE n.nspname = 'public' AND p.proname LIKE 'reunion\_%'
            LOOP
                EXECUTE format('REVOKE EXECUTE ON FUNCTION %s FROM PUBLIC', f);
                EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO reunion_app', f);
            END LOOP;
        END $exec$;

        -- reunion_app is a role of the whole server, not of one database. Without this, another database's owner (who is also a
        -- member of it) could connect here and SET ROLE to it. Only the owner and administrators connect to this database.
        DO $conn$ BEGIN
            EXECUTE format('REVOKE CONNECT ON DATABASE %I FROM PUBLIC', current_database());
        END $conn$;

        """;

    /// <summary>Policies for the tables that aren't "a universe's rows".</summary>
    private const string Tables = """
        ALTER TABLE "DocumentAutoSaves" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_all ON "DocumentAutoSaves" FOR ALL
            USING ("UserId" = reunion_uid() AND "UniverseId" IN (SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = reunion_uid()))
            WITH CHECK ("UserId" = reunion_uid() AND "UniverseId" IN (SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = reunion_uid() AND "Role" >= 2));

        -- Administrators see every universe's row (metadata) but, with no policy of that kind on the content tables, nothing in it
        -- until a recorded self-grant gives them a UniverseAccess row (W-03.6). The owner counts while the universe is being made.
        ALTER TABLE "Universes" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "Universes" FOR SELECT
            USING (reunion_is_admin() OR "OwnerUserId" = reunion_uid() OR "Id" IN (SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = reunion_uid()));
        CREATE POLICY rl_insert ON "Universes" FOR INSERT WITH CHECK ("OwnerUserId" = reunion_uid());
        CREATE POLICY rl_update ON "Universes" FOR UPDATE USING (reunion_is_admin() OR "OwnerUserId" = reunion_uid()) WITH CHECK (true);

        ALTER TABLE "UniverseGrants" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "UniverseGrants" FOR SELECT
            USING (reunion_is_admin() OR "UniverseId" IN (SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = reunion_uid()));
        CREATE POLICY rl_insert ON "UniverseGrants" FOR INSERT
            WITH CHECK (reunion_is_admin() OR "UniverseId" IN (SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = reunion_uid() AND "Role" >= 3));
        CREATE POLICY rl_update ON "UniverseGrants" FOR UPDATE
            USING (reunion_is_admin() OR "UniverseId" IN (SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = reunion_uid() AND "Role" >= 3))
            WITH CHECK (reunion_is_admin() OR "UniverseId" IN (SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = reunion_uid() AND "Role" >= 3));

        -- Written only by reunion_recompute_universe (SECURITY DEFINER), so there is no write policy.
        ALTER TABLE "UniverseAccess" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "UniverseAccess" FOR SELECT USING ("UserId" = reunion_uid() OR reunion_is_admin());

        ALTER TABLE "Groups" ENABLE ROW LEVEL SECURITY;
        -- A group's name is also visible to whoever can see a grant to it, so a Manager's sharing panel can name it.
        CREATE POLICY rl_read ON "Groups" FOR SELECT
            USING (reunion_is_admin() OR reunion_is_group_member("Id")
                   OR "Id" IN (SELECT "AudienceId" FROM "UniverseGrants" WHERE "AudienceType" = 1 AND "ValidTo" IS NULL));
        CREATE POLICY rl_insert ON "Groups" FOR INSERT WITH CHECK (reunion_is_admin());
        CREATE POLICY rl_update ON "Groups" FOR UPDATE USING (reunion_is_admin()) WITH CHECK (reunion_is_admin());

        ALTER TABLE "GroupMemberships" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "GroupMemberships" FOR SELECT
            USING (reunion_is_admin() OR "UserId" = reunion_uid() OR reunion_is_group_admin("GroupId"));
        CREATE POLICY rl_insert ON "GroupMemberships" FOR INSERT WITH CHECK (reunion_is_admin() OR reunion_is_group_admin("GroupId"));
        CREATE POLICY rl_update ON "GroupMemberships" FOR UPDATE
            USING (reunion_is_admin() OR reunion_is_group_admin("GroupId") OR "UserId" = reunion_uid())
            WITH CHECK (reunion_is_admin() OR reunion_is_group_admin("GroupId") OR "UserId" = reunion_uid());

        ALTER TABLE "Invites" ENABLE ROW LEVEL SECURITY;
        -- Anyone may make a plain invite (the app lets only administrators and group administrators); a reset link or anything
        -- else is an administrator's alone, so a slip in the app can't hand a signed-in user someone else's account.
        CREATE POLICY rl_read ON "Invites" FOR SELECT USING (reunion_is_admin() OR "CreatedBy" = reunion_uid());
        CREATE POLICY rl_insert ON "Invites" FOR INSERT WITH CHECK (reunion_is_admin() OR ("CreatedBy" = reunion_uid() AND "Kind" = 0 AND "TargetUserId" IS NULL));
        CREATE POLICY rl_update ON "Invites" FOR UPDATE USING (reunion_is_admin() OR "CreatedBy" = reunion_uid())
            WITH CHECK (reunion_is_admin() OR ("CreatedBy" = reunion_uid() AND "Kind" = 0 AND "TargetUserId" IS NULL));
        CREATE POLICY rl_delete ON "Invites" FOR DELETE USING (reunion_is_admin());

        ALTER TABLE "ServerSettings" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "ServerSettings" FOR SELECT USING (reunion_signed_in());
        CREATE POLICY rl_insert ON "ServerSettings" FOR INSERT WITH CHECK (reunion_is_admin());
        CREATE POLICY rl_update ON "ServerSettings" FOR UPDATE USING (reunion_is_admin()) WITH CHECK (reunion_is_admin());

        -- Everyone signed in reads names for attribution; accounts are made by an administrator or by a redeemed invite.
        ALTER TABLE "Users" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "Users" FOR SELECT USING (reunion_signed_in());
        CREATE POLICY rl_insert ON "Users" FOR INSERT WITH CHECK (reunion_is_admin());
        CREATE POLICY rl_update ON "Users" FOR UPDATE USING (reunion_is_admin()) WITH CHECK (reunion_is_admin());

        -- Append-only: no update or delete policy, so nobody changes it afterwards (W-03.6). Read by the universe's Managers and administrators.
        ALTER TABLE "UniverseOwnerChanges" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "UniverseOwnerChanges" FOR SELECT
            USING (reunion_is_admin() OR "UniverseId" IN (SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = reunion_uid() AND "Role" >= 3));
        CREATE POLICY rl_insert ON "UniverseOwnerChanges" FOR INSERT
            WITH CHECK ("ChangedBy" = reunion_uid() AND (reunion_is_admin() OR "PreviousOwnerId" = reunion_uid()));

        ALTER TABLE "UserPreferences" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_all ON "UserPreferences" FOR ALL USING ("UserId" = reunion_uid()) WITH CHECK ("UserId" = reunion_uid());

        ALTER TABLE "UniverseTemplates" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "UniverseTemplates" FOR SELECT USING (reunion_signed_in());
        CREATE POLICY rl_insert ON "UniverseTemplates" FOR INSERT WITH CHECK (reunion_is_admin());
        CREATE POLICY rl_update ON "UniverseTemplates" FOR UPDATE USING (reunion_is_admin()) WITH CHECK (reunion_is_admin());

        """;
}
