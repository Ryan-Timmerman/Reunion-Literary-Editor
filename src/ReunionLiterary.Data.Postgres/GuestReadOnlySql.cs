namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// The <c>GuestReadOnly</c> migration (hand-written, like the rest of the row-level security). The guest account is every visitor who
/// hasn't signed in, so it must stay read-only whatever the rows say: before this, a grant to the guest, a group it was added to or
/// ownership handed to it gave every anonymous visitor that role. Now the recompute gives the guest Viewer from a global grant and
/// nothing else, matching <c>AccessRules.Effective</c>, and the universes it could reach are recomputed so any such access ends.
/// </summary>
internal static class GuestReadOnlySql
{
    public static string Up() => """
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
                        -- The guest is every visitor who hasn't signed in: Viewer from a global grant and nothing else, never
                        -- ownership, its own grant, a group's or Everyone's.
                        WHEN c.uid = '00000000-0000-7000-8000-000000000001'::uuid
                            THEN CASE WHEN EXISTS (SELECT 1 FROM grants g WHERE g.t = 3 AND g.r > 0) THEN 1 ELSE 0 END
                        WHEN c.uid = v_owner THEN 4
                        WHEN EXISTS (SELECT 1 FROM grants g WHERE g.t = 0 AND g.a = c.uid)
                            THEN (SELECT g.r FROM grants g WHERE g.t = 0 AND g.a = c.uid)
                        ELSE COALESCE((
                            -- A global grant is read-only whatever its stored role.
                            SELECT max(CASE WHEN g.t = 3 THEN 1 ELSE g.r END) FROM grants g
                            WHERE g.r > 0 AND (g.t IN (2, 3) OR (g.t = 1 AND EXISTS (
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

        -- End whatever the guest was given before: every universe it can reach is worked out again under the new rule.
        SELECT count(*) FROM reunion_recompute_universes(ARRAY(
            SELECT "UniverseId" FROM "UniverseAccess" WHERE "UserId" = '00000000-0000-7000-8000-000000000001'::uuid));
        """;

    /// <summary>Puts the previous recompute back. Access already worked out is left as it is until the next change recomputes it.</summary>
    public static string Down() => GlobalVisibilitySql.RecomputeUniverse;
}
