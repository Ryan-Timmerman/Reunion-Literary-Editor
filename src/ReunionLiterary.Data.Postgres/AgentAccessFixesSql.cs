namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// The <c>AgentAccessFixes</c> migration (hand-written, like the rest of the row-level security, A.11; W-14):
/// <list type="bullet">
/// <item>Deleting a universe (A.4) also deletes its agent access history, whose foreign key otherwise refused the delete. Its purge
/// records stay, like the record of its owners: they have no foreign key and hold counts only.</item>
/// <item>A token can only be revoked once made (W-14.2): its user can't take a revoke back, raise its cap or make it last longer, and a
/// new one is capped at Editor and a year whatever the service is bypassed with.</item>
/// </list>
/// </summary>
internal static class AgentAccessFixesSql
{
    public static string Up() => """
        CREATE OR REPLACE FUNCTION reunion_delete_universe(p_universe uuid, p_filter_key text, p_view_key text, p_selection_prefix text, p_last_universe_key text)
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
            DELETE FROM "UniverseAgentAccess" WHERE "UniverseId" = p_universe;
            DELETE FROM "UserPreferences"
                WHERE "Key" = p_filter_key OR "Key" = p_view_key OR left("Key", length(p_selection_prefix)) = p_selection_prefix
                   OR ("Key" = p_last_universe_key AND "Value" = p_universe::text);
            DELETE FROM "Universes" WHERE "Id" = p_universe;
        END
        $fn$;

        -- 1 and 2 are Viewer and Editor (UniverseRole): an agent never has more (W-14.4). A token lives at most a year (AgentService.MaxLifetime).
        ALTER TABLE "AgentTokens" ADD CONSTRAINT "CK_AgentTokens_RoleCap" CHECK ("RoleCap" IN (1, 2));
        ALTER TABLE "AgentTokens" ADD CONSTRAINT "CK_AgentTokens_Lifetime"
            CHECK ("ExpiresAt" > "CreatedAt" AND "ExpiresAt" <= "CreatedAt" + interval '366 days');

        -- The one change a token may get is its revoke, once: whatever the update policy allows, nothing else about it changes.
        CREATE FUNCTION reunion_guard_agent_token() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF OLD."RevokedAt" IS NOT NULL THEN
                RAISE EXCEPTION 'A revoked token can''t be changed.' USING ERRCODE = '42501';
            END IF;

            IF NEW."RevokedAt" IS NULL OR NEW."RevokedBy" IS NULL
               OR (to_jsonb(NEW) - 'RevokedAt' - 'RevokedBy') IS DISTINCT FROM (to_jsonb(OLD) - 'RevokedAt' - 'RevokedBy') THEN
                RAISE EXCEPTION 'A token can only be revoked.' USING ERRCODE = '42501';
            END IF;

            RETURN NEW;
        END
        $$;
        REVOKE EXECUTE ON FUNCTION reunion_guard_agent_token() FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_guard_agent_token() TO reunion_app;
        CREATE TRIGGER rl_guard_agent_token BEFORE UPDATE ON "AgentTokens" FOR EACH ROW EXECUTE FUNCTION reunion_guard_agent_token();
        """;

    public static string Down() => """
        DROP TRIGGER IF EXISTS rl_guard_agent_token ON "AgentTokens";
        DROP FUNCTION IF EXISTS reunion_guard_agent_token();
        ALTER TABLE "AgentTokens" DROP CONSTRAINT IF EXISTS "CK_AgentTokens_Lifetime";
        ALTER TABLE "AgentTokens" DROP CONSTRAINT IF EXISTS "CK_AgentTokens_RoleCap";

        CREATE OR REPLACE FUNCTION reunion_delete_universe(p_universe uuid, p_filter_key text, p_view_key text, p_selection_prefix text, p_last_universe_key text)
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
        """;
}
