namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// The <c>GlobalVisibility</c> migration (hand-written, like the rest of the row-level security): a global grant (audience 3) gives
/// every account, and the built-in guest account that stands in for visitors who haven't signed in, the Viewer role. The guest
/// (a fixed ID, <c>GuestAccount.UserId</c>) never gets Everyone's grant, and can't write anything personal.
/// </summary>
internal static class GlobalVisibilitySql
{
    public static string Up() => """
        CREATE FUNCTION reunion_is_guest() RETURNS boolean LANGUAGE sql STABLE AS
            $$ SELECT reunion_uid() = '00000000-0000-7000-8000-000000000001'::uuid $$;
        REVOKE EXECUTE ON FUNCTION reunion_is_guest() FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_is_guest() TO reunion_app;

        """ + RecomputeUniverse + """
        CREATE OR REPLACE FUNCTION reunion_recompute_everyone()
        RETURNS TABLE (out_universe uuid, out_user uuid, out_old integer, out_new integer)
        LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
            SELECT * FROM reunion_recompute_universes(ARRAY(
                SELECT "UniverseId" FROM "UniverseGrants" WHERE "AudienceType" IN (2, 3) AND "ValidTo" IS NULL))
        $$;

        CREATE OR REPLACE FUNCTION reunion_recompute_user(p_user uuid)
        RETURNS TABLE (out_universe uuid, out_user uuid, out_old integer, out_new integer)
        LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
            SELECT * FROM reunion_recompute_universes(ARRAY(
                SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = p_user
                UNION SELECT "Id" FROM "Universes" WHERE "OwnerUserId" = p_user
                UNION SELECT g."UniverseId" FROM "UniverseGrants" g
                    WHERE g."ValidTo" IS NULL AND (
                        g."AudienceType" IN (2, 3)
                        OR (g."AudienceType" = 0 AND g."AudienceId" = p_user)
                        OR (g."AudienceType" = 1 AND g."AudienceId" IN (SELECT "GroupId" FROM "GroupMemberships" WHERE "UserId" = p_user AND "ValidTo" IS NULL)))))
        $$;

        -- The guest reads only the people it needs to name: itself and the owners of the universes it can read (which are the global ones).
        DROP POLICY rl_read ON "Users";
        CREATE POLICY rl_read ON "Users" FOR SELECT
            USING ((reunion_signed_in() AND NOT reunion_is_guest()) OR "Id" = reunion_uid()
                   OR (reunion_is_guest() AND "Id" IN (SELECT "OwnerUserId" FROM "Universes")));

        -- The guest owns nothing, saves no preferences (they would be shared by every visitor) and invites no one.
        DROP POLICY rl_insert ON "Universes";
        CREATE POLICY rl_insert ON "Universes" FOR INSERT WITH CHECK ("OwnerUserId" = reunion_uid() AND NOT reunion_is_guest());

        DROP POLICY rl_all ON "UserPreferences";
        CREATE POLICY rl_all ON "UserPreferences" FOR ALL USING ("UserId" = reunion_uid()) WITH CHECK ("UserId" = reunion_uid() AND NOT reunion_is_guest());

        DROP POLICY rl_insert ON "Invites";
        CREATE POLICY rl_insert ON "Invites" FOR INSERT
            WITH CHECK (reunion_is_admin() OR (NOT reunion_is_guest() AND "CreatedBy" = reunion_uid() AND "Kind" = 0 AND "TargetUserId" IS NULL));
        """;

    /// <summary>
    /// <c>reunion_recompute_universe</c> as this migration made it. The <c>GuestReadOnly</c> migration replaces it, and puts this back on the way down.
    /// </summary>
    public static string RecomputeUniverse => """
        CREATE OR REPLACE FUNCTION reunion_recompute_universe(p_universe uuid)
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
                UNION SELECT u."Id" FROM "Users" u WHERE EXISTS (SELECT 1 FROM grants g WHERE g.t IN (2, 3) AND g.r > 0)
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
                            -- A global grant is read-only whatever its stored role; the guest gets nothing else (Everyone's is for accounts).
                            SELECT max(CASE WHEN g.t = 3 THEN 1 ELSE g.r END) FROM grants g
                            WHERE g.r > 0 AND ((g.t = 2 AND c.uid <> '00000000-0000-7000-8000-000000000001'::uuid) OR g.t = 3 OR (g.t = 1 AND EXISTS (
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

        """;

    /// <summary>
    /// Puts the policies back. The recompute functions are left as they are: they only differ for global grants, which would then
    /// stay as history rows nobody can create.
    /// </summary>
    public static string Down() => """
        DROP POLICY rl_read ON "Users";
        CREATE POLICY rl_read ON "Users" FOR SELECT USING (reunion_signed_in());
        DROP POLICY rl_insert ON "Universes";
        CREATE POLICY rl_insert ON "Universes" FOR INSERT WITH CHECK ("OwnerUserId" = reunion_uid());
        DROP POLICY rl_all ON "UserPreferences";
        CREATE POLICY rl_all ON "UserPreferences" FOR ALL USING ("UserId" = reunion_uid()) WITH CHECK ("UserId" = reunion_uid());
        DROP POLICY rl_insert ON "Invites";
        CREATE POLICY rl_insert ON "Invites" FOR INSERT WITH CHECK (reunion_is_admin() OR ("CreatedBy" = reunion_uid() AND "Kind" = 0 AND "TargetUserId" IS NULL));
        DROP FUNCTION reunion_is_guest();
        """;
}
