namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// The hand-written part of the <c>AgentAccess</c> migration (W-14): row-level security for the agent tables (A.11: a new table gets its
/// policy in the same migration) and the purge function (W-14.7). Read with <see cref="RowLevelSecuritySql"/>, whose helpers it uses.
/// </summary>
internal static class AgentAccessSql
{
    private const string AtLeastManager = "\"UniverseId\" IN (SELECT \"UniverseId\" FROM \"UniverseAccess\" WHERE \"UserId\" = reunion_uid() AND \"Role\" >= 3)";

    private const string IsOwner = "\"UniverseId\" IN (SELECT \"UniverseId\" FROM \"UniverseAccess\" WHERE \"UserId\" = reunion_uid() AND \"Role\" = 4)";

    private const string Readable = "\"UniverseId\" IN (SELECT \"UniverseId\" FROM \"UniverseAccess\" WHERE \"UserId\" = reunion_uid())";

    /// <summary>The purge function as first built (W-14.7), without its CREATE: <see cref="UnwindFixesDown"/> puts it back.</summary>
    private const string PurgeV1 = """
        FUNCTION reunion_purge_agent_revisions(p_universe uuid, p_since timestamptz)
        RETURNS TABLE (out_node_revisions integer, out_document_revisions integer, out_nodes integer, out_skipped integer)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
        DECLARE
            v_node_revisions integer;
            v_document_revisions integer;
            v_nodes integer;
            v_skipped integer;
            v_rows integer;
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM "UniverseAccess" WHERE "UniverseId" = p_universe AND "UserId" = reunion_uid() AND "Role" = 4) THEN
                RAISE EXCEPTION 'Only the universe''s owner can purge agents'' changes.' USING ERRCODE = '42501';
            END IF;

            PERFORM pg_advisory_xact_lock(reunion_lock_key(p_universe));
            DROP TABLE IF EXISTS pg_temp.reunion_purge;
            CREATE TEMP TABLE reunion_purge ON COMMIT DROP AS
                SELECT DISTINCT a.id, false AS made, false AS skip FROM (
                    SELECT "NodeId" AS id FROM "NodeRevisions"
                        WHERE "UniverseId" = p_universe AND "ValidFrom" >= p_since AND "AgentTokenId" IS NOT NULL
                    UNION
                    SELECT "NodeId" FROM "DocumentRevisions"
                        WHERE "UniverseId" = p_universe AND "ValidFrom" >= p_since AND "AgentTokenId" IS NOT NULL) a;

            UPDATE reunion_purge p SET made = NOT EXISTS (SELECT 1 FROM "NodeRevisions" r WHERE r."NodeId" = p.id AND r."ValidFrom" < p_since);

            UPDATE reunion_purge p SET skip = true
            WHERE EXISTS (SELECT 1 FROM "NodeRevisions" r WHERE r."NodeId" = p.id AND r."ValidFrom" >= p_since AND r."AgentTokenId" IS NULL AND NOT r."IsAgentUndo")
               OR EXISTS (SELECT 1 FROM "DocumentRevisions" d WHERE d."NodeId" = p.id AND d."ValidFrom" >= p_since AND d."AgentTokenId" IS NULL AND NOT d."IsAgentUndo")
               OR EXISTS (SELECT 1 FROM "DocumentVersionTags" t JOIN "DocumentRevisions" d ON d."Id" = t."DocumentRevisionId"
                          WHERE d."NodeId" = p.id AND d."ValidFrom" >= p_since)
               OR EXISTS (SELECT 1 FROM "DocumentAutoSaves" s JOIN "DocumentRevisions" d ON d."Id" = s."BaseDocumentRevisionId"
                          WHERE s."NodeId" = p.id AND d."ValidFrom" >= p_since
                            AND (p.made OR NOT EXISTS (SELECT 1 FROM "DocumentRevisions" e WHERE e."NodeId" = p.id AND e."ValidFrom" < p_since)))
               OR (p.made AND EXISTS (SELECT 1 FROM "NodeReferences" x WHERE x."SourceNodeId" = p.id OR x."TargetNodeId" = p.id));

            -- An item the agent made stays while anything that stays names it as its parent (repeated: skipping one can keep its parent).
            LOOP
                UPDATE reunion_purge p SET skip = true
                WHERE p.made AND NOT p.skip AND EXISTS (
                    SELECT 1 FROM "NodeRevisions" c
                    WHERE c."ParentNodeId" = p.id AND c."NodeId" <> p.id
                      AND NOT EXISTS (SELECT 1 FROM reunion_purge q WHERE q.id = c."NodeId" AND NOT q.skip AND (q.made OR c."ValidFrom" >= p_since)));
                GET DIAGNOSTICS v_rows = ROW_COUNT;
                EXIT WHEN v_rows = 0;
            END LOOP;

            -- Drafts on kept items that started from purged text start from the text before it instead.
            UPDATE "DocumentAutoSaves" s
            SET "BaseDocumentRevisionId" = (SELECT e."Id" FROM "DocumentRevisions" e WHERE e."NodeId" = s."NodeId" AND e."ValidFrom" < p_since
                                            ORDER BY e."ValidFrom" DESC LIMIT 1)
            WHERE s."NodeId" IN (SELECT id FROM reunion_purge WHERE NOT skip AND NOT made)
              AND s."BaseDocumentRevisionId" IN (SELECT d."Id" FROM "DocumentRevisions" d WHERE d."NodeId" = s."NodeId" AND d."ValidFrom" >= p_since);

            -- Items the agent made go whole (an unwind's tombstone with them); other items lose the agents' revisions only.
            DELETE FROM "DocumentRevisions" d USING reunion_purge p
            WHERE d."NodeId" = p.id AND NOT p.skip AND d."ValidFrom" >= p_since AND (p.made OR d."AgentTokenId" IS NOT NULL);
            GET DIAGNOSTICS v_document_revisions = ROW_COUNT;

            DELETE FROM "NodeRevisions" r USING reunion_purge p
            WHERE r."NodeId" = p.id AND NOT p.skip AND r."ValidFrom" >= p_since AND (p.made OR r."AgentTokenId" IS NOT NULL);
            GET DIAGNOSTICS v_node_revisions = ROW_COUNT;

            DELETE FROM "Nodes" n USING reunion_purge p WHERE n."Id" = p.id AND p.made AND NOT p.skip;
            GET DIAGNOSTICS v_nodes = ROW_COUNT;

            -- Close the gaps: each kept revision of a kept item now lasts until the next one, and the last is current again.
            UPDATE "NodeRevisions" r SET "ValidTo" = x.next
            FROM (SELECT "Id", lead("ValidFrom") OVER (PARTITION BY "NodeId" ORDER BY "ValidFrom") AS next
                  FROM "NodeRevisions" WHERE "NodeId" IN (SELECT id FROM reunion_purge WHERE NOT skip AND NOT made)) x
            WHERE r."Id" = x."Id" AND r."ValidTo" IS DISTINCT FROM x.next;

            UPDATE "DocumentRevisions" r SET "ValidTo" = x.next
            FROM (SELECT "Id", lead("ValidFrom") OVER (PARTITION BY "NodeId" ORDER BY "ValidFrom") AS next
                  FROM "DocumentRevisions" WHERE "NodeId" IN (SELECT id FROM reunion_purge WHERE NOT skip AND NOT made)) x
            WHERE r."Id" = x."Id" AND r."ValidTo" IS DISTINCT FROM x.next;

            SELECT count(*) INTO v_skipped FROM reunion_purge WHERE skip;
            RETURN QUERY SELECT v_node_revisions, v_document_revisions, v_nodes, v_skipped;
        END
        $fn$;
        """;

    public static string Up() => $$"""
        -- A user's own tokens; administrators read and revoke anyone's. Never deleted: revisions name them (W-14.6). The guest has none.
        ALTER TABLE "AgentTokens" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "AgentTokens" FOR SELECT USING ("UserId" = reunion_uid() OR reunion_is_admin());
        CREATE POLICY rl_insert ON "AgentTokens" FOR INSERT
            WITH CHECK ("UserId" = reunion_uid() AND "UserId" <> '00000000-0000-7000-8000-000000000001'::uuid AND "RevokedAt" IS NULL);
        CREATE POLICY rl_update ON "AgentTokens" FOR UPDATE
            USING ("UserId" = reunion_uid() OR reunion_is_admin()) WITH CHECK ("UserId" = reunion_uid() OR reunion_is_admin());

        -- Anyone who can read the universe sees whether agents may use it. Its Managers ask and turn it off; only an administrator
        -- approves or denies (W-14.3). History rows only ever get their end set (the same guard as grants).
        ALTER TABLE "UniverseAgentAccess" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "UniverseAgentAccess" FOR SELECT USING (reunion_is_admin() OR {{Readable}});
        CREATE POLICY rl_insert ON "UniverseAgentAccess" FOR INSERT
            WITH CHECK ("EditedBy" = reunion_uid() AND (reunion_is_admin() OR ({{AtLeastManager}} AND "State" IN (0, 1))));
        CREATE POLICY rl_update ON "UniverseAgentAccess" FOR UPDATE
            USING (reunion_is_admin() OR {{AtLeastManager}}) WITH CHECK (reunion_is_admin() OR {{AtLeastManager}});
        CREATE TRIGGER rl_guard_versioned BEFORE UPDATE ON "UniverseAgentAccess" FOR EACH ROW EXECUTE FUNCTION reunion_guard_versioned();

        -- Append-only: the owner records a purge; its Managers and administrators read the record.
        ALTER TABLE "AgentPurges" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "AgentPurges" FOR SELECT USING (reunion_is_admin() OR {{AtLeastManager}});
        CREATE POLICY rl_insert ON "AgentPurges" FOR INSERT WITH CHECK ("PurgedBy" = reunion_uid() AND {{IsOwner}});

        -- Purge (W-14.7): deletes agents' revisions from p_since on, the one exception to append-only history. Rows are deleted only
        -- here, which checks for itself that the caller owns the universe. An item is skipped (left whole) when a person changed it since
        -- (an unwind's own revisions don't count), a label marks the agent's text, a draft can't be moved back to earlier text, or an item
        -- the agent made is still linked to or still has something under it that stays. Reads IDs and times only, never content (A.13).
        CREATE {{PurgeV1}}
        REVOKE EXECUTE ON FUNCTION reunion_purge_agent_revisions(uuid, timestamptz) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_purge_agent_revisions(uuid, timestamptz) TO reunion_app;
        """;

    public static string Down() => """
        DROP FUNCTION IF EXISTS reunion_purge_agent_revisions(uuid, timestamptz);
        DROP TRIGGER IF EXISTS rl_guard_versioned ON "UniverseAgentAccess";
        """;

    /// <summary>
    /// The <c>AgentUnwindFixes</c> migration: purge as rebuilt after the Phase 11 review (W-14.7). Per item it finds the agent's first
    /// revision since <c>p_since</c> (items and documents apart); only a person's revision after that one keeps the item, and an item the
    /// agent made is one whose first revision is the agent's. It removes, with the agent's revisions, an unwind's revisions that put an
    /// agent's text back (a later unwind from an earlier time follows them), so no agent text is left credited to a person. Links the
    /// agent's delete ended live on: an unwind's reopened link is merged into the one the delete ended, and with no unwind the ended link
    /// is reopened when both ends are live again. The undo check compares the stored values an unwind copies as they are; nothing is
    /// computed from content (A.13).
    /// </summary>
    public static string UnwindFixesUp() => """
        CREATE OR REPLACE FUNCTION reunion_purge_agent_revisions(p_universe uuid, p_since timestamptz)
        RETURNS TABLE (out_node_revisions integer, out_document_revisions integer, out_nodes integer, out_skipped integer)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
        DECLARE
            v_node_revisions integer;
            v_document_revisions integer;
            v_nodes integer;
            v_skipped integer;
            v_rows integer;
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM "UniverseAccess" WHERE "UniverseId" = p_universe AND "UserId" = reunion_uid() AND "Role" = 4) THEN
                RAISE EXCEPTION 'Only the universe''s owner can purge agents'' changes.' USING ERRCODE = '42501';
            END IF;

            PERFORM pg_advisory_xact_lock(reunion_lock_key(p_universe));
            DROP TABLE IF EXISTS pg_temp.reunion_purge;
            DROP TABLE IF EXISTS pg_temp.reunion_purge_nodes;
            DROP TABLE IF EXISTS pg_temp.reunion_purge_docs;
            DROP TABLE IF EXISTS pg_temp.reunion_purge_links;

            -- Each item an agent changed, with the agent's first item and document revisions since p_since.
            CREATE TEMP TABLE reunion_purge ON COMMIT DROP AS
                SELECT a.id, min(a.node_first) AS node_first, min(a.doc_first) AS doc_first, false AS made, false AS skip FROM (
                    SELECT "NodeId" AS id, "ValidFrom" AS node_first, NULL::timestamptz AS doc_first FROM "NodeRevisions"
                        WHERE "UniverseId" = p_universe AND "ValidFrom" >= p_since AND "AgentTokenId" IS NOT NULL
                    UNION ALL
                    SELECT "NodeId", NULL::timestamptz, "ValidFrom" FROM "DocumentRevisions"
                        WHERE "UniverseId" = p_universe AND "ValidFrom" >= p_since AND "AgentTokenId" IS NOT NULL) a
                GROUP BY a.id;

            UPDATE reunion_purge p SET made = p.node_first IS NOT NULL
                AND NOT EXISTS (SELECT 1 FROM "NodeRevisions" r WHERE r."NodeId" = p.id AND r."ValidFrom" < p.node_first);

            -- The revisions that go: all of a made item's; otherwise the agents', and an unwind's that put an agent's revision back.
            CREATE TEMP TABLE reunion_purge_nodes ON COMMIT DROP AS
                SELECT r."Id" AS id, r."NodeId" AS node FROM "NodeRevisions" r JOIN reunion_purge p ON p.id = r."NodeId"
                WHERE r."ValidFrom" >= p_since AND (p.made OR r."AgentTokenId" IS NOT NULL OR (r."IsAgentUndo" AND EXISTS (
                    SELECT 1 FROM "NodeRevisions" a
                    WHERE a."NodeId" = r."NodeId" AND a."ValidFrom" >= p_since AND a."AgentTokenId" IS NOT NULL
                      AND a."ParentNodeId" IS NOT DISTINCT FROM r."ParentNodeId" AND a."Sort" = r."Sort" AND a."IsDeleted" = r."IsDeleted"
                      AND a."Name" = r."Name" AND a."Description" = r."Description" AND a."StartText" = r."StartText" AND a."EndText" = r."EndText"
                      AND a."TagShape" = r."TagShape" AND a."TagFill" = r."TagFill" AND a."TagStroke" = r."TagStroke"
                      AND a."TagBackground" = r."TagBackground")));

            CREATE TEMP TABLE reunion_purge_docs ON COMMIT DROP AS
                SELECT d."Id" AS id, d."NodeId" AS node FROM "DocumentRevisions" d JOIN reunion_purge p ON p.id = d."NodeId"
                WHERE d."ValidFrom" >= p_since AND (p.made OR d."AgentTokenId" IS NOT NULL OR (d."IsAgentUndo" AND EXISTS (
                    SELECT 1 FROM "DocumentRevisions" a
                    WHERE a."NodeId" = d."NodeId" AND a."ValidFrom" >= p_since AND a."AgentTokenId" IS NOT NULL
                      AND a."ContentHtml" = d."ContentHtml")));

            UPDATE reunion_purge p SET skip = true
            WHERE EXISTS (SELECT 1 FROM "NodeRevisions" r WHERE r."NodeId" = p.id AND r."ValidFrom" > p.node_first
                            AND r."AgentTokenId" IS NULL AND NOT r."IsAgentUndo")
               OR EXISTS (SELECT 1 FROM "DocumentRevisions" d WHERE d."NodeId" = p.id AND d."ValidFrom" > p.doc_first
                            AND d."AgentTokenId" IS NULL AND NOT d."IsAgentUndo")
               OR EXISTS (SELECT 1 FROM "DocumentVersionTags" t JOIN reunion_purge_docs x ON x.id = t."DocumentRevisionId" WHERE x.node = p.id)
               OR EXISTS (SELECT 1 FROM "DocumentAutoSaves" s JOIN reunion_purge_docs x ON x.id = s."BaseDocumentRevisionId"
                          JOIN "DocumentRevisions" b ON b."Id" = s."BaseDocumentRevisionId"
                          WHERE s."NodeId" = p.id
                            AND (p.made OR NOT EXISTS (SELECT 1 FROM "DocumentRevisions" e WHERE e."NodeId" = p.id AND e."ValidFrom" < b."ValidFrom"
                                                          AND e."Id" NOT IN (SELECT id FROM reunion_purge_docs))))
               OR (p.made AND EXISTS (SELECT 1 FROM "NodeReferences" x WHERE x."SourceNodeId" = p.id OR x."TargetNodeId" = p.id));

            -- An item the agent made stays while anything that stays names it as its parent (repeated: skipping one can keep its parent).
            LOOP
                UPDATE reunion_purge p SET skip = true
                WHERE p.made AND NOT p.skip AND EXISTS (
                    SELECT 1 FROM "NodeRevisions" c
                    WHERE c."ParentNodeId" = p.id AND c."NodeId" <> p.id
                      AND NOT EXISTS (SELECT 1 FROM reunion_purge_nodes x JOIN reunion_purge q ON q.id = x.node WHERE x.id = c."Id" AND NOT q.skip));
                GET DIAGNOSTICS v_rows = ROW_COUNT;
                EXIT WHEN v_rows = 0;
            END LOOP;

            -- Drafts on kept items that started from purged text start from the text before it instead.
            UPDATE "DocumentAutoSaves" s
            SET "BaseDocumentRevisionId" = (
                SELECT e."Id" FROM "DocumentRevisions" e
                WHERE e."NodeId" = s."NodeId" AND e."Id" NOT IN (SELECT id FROM reunion_purge_docs)
                  AND e."ValidFrom" < (SELECT b."ValidFrom" FROM "DocumentRevisions" b WHERE b."Id" = s."BaseDocumentRevisionId")
                ORDER BY e."ValidFrom" DESC LIMIT 1)
            WHERE s."NodeId" IN (SELECT id FROM reunion_purge WHERE NOT skip AND NOT made)
              AND s."BaseDocumentRevisionId" IN (SELECT id FROM reunion_purge_docs);

            -- Links an agent's delete ended (closed at its tombstone's time, A.4), with the link an unwind reopened for each, if any.
            CREATE TEMP TABLE reunion_purge_links ON COMMIT DROP AS
                SELECT l."Id" AS id, m."Id" AS reopened, m."ValidTo" AS reopened_to, m."EndedBy" AS reopened_by
                FROM "NodeReferences" l
                LEFT JOIN LATERAL (
                    SELECT o."Id", o."ValidTo", o."EndedBy" FROM "NodeReferences" o
                    WHERE o."SourceNodeId" = l."SourceNodeId" AND o."TargetNodeId" = l."TargetNodeId" AND o."ReferenceTypeId" = l."ReferenceTypeId"
                      AND o."StartText" = l."StartText" AND o."ValidFrom" >= l."ValidTo"
                      AND EXISTS (SELECT 1 FROM "NodeRevisions" u WHERE u."NodeId" IN (l."SourceNodeId", l."TargetNodeId")
                                    AND u."IsAgentUndo" AND u."ValidFrom" = o."ValidFrom")
                    ORDER BY o."ValidFrom" LIMIT 1) m ON true
                WHERE l."UniverseId" = p_universe AND l."ValidTo" IS NOT NULL AND EXISTS (
                    SELECT 1 FROM reunion_purge_nodes x JOIN reunion_purge p ON p.id = x.node JOIN "NodeRevisions" t ON t."Id" = x.id
                    WHERE NOT p.skip AND NOT p.made AND t."IsDeleted" AND t."AgentTokenId" IS NOT NULL AND t."ValidFrom" = l."ValidTo"
                      AND t."NodeId" IN (l."SourceNodeId", l."TargetNodeId"));

            -- Items the agent made go whole (an unwind's tombstone with them); other items lose the revisions chosen above.
            DELETE FROM "DocumentRevisions" d USING reunion_purge_docs x, reunion_purge p
            WHERE d."Id" = x.id AND p.id = x.node AND NOT p.skip;
            GET DIAGNOSTICS v_document_revisions = ROW_COUNT;

            DELETE FROM "NodeRevisions" r USING reunion_purge_nodes x, reunion_purge p
            WHERE r."Id" = x.id AND p.id = x.node AND NOT p.skip;
            GET DIAGNOSTICS v_node_revisions = ROW_COUNT;

            DELETE FROM "Nodes" n USING reunion_purge p WHERE n."Id" = p.id AND p.made AND NOT p.skip;
            GET DIAGNOSTICS v_nodes = ROW_COUNT;

            -- Close the gaps: each kept revision of a kept item now lasts until the next one, and the last is current again.
            UPDATE "NodeRevisions" r SET "ValidTo" = x.next
            FROM (SELECT "Id", lead("ValidFrom") OVER (PARTITION BY "NodeId" ORDER BY "ValidFrom") AS next
                  FROM "NodeRevisions" WHERE "NodeId" IN (SELECT id FROM reunion_purge WHERE NOT skip AND NOT made)) x
            WHERE r."Id" = x."Id" AND r."ValidTo" IS DISTINCT FROM x.next;

            UPDATE "DocumentRevisions" r SET "ValidTo" = x.next
            FROM (SELECT "Id", lead("ValidFrom") OVER (PARTITION BY "NodeId" ORDER BY "ValidFrom") AS next
                  FROM "DocumentRevisions" WHERE "NodeId" IN (SELECT id FROM reunion_purge WHERE NOT skip AND NOT made)) x
            WHERE r."Id" = x."Id" AND r."ValidTo" IS DISTINCT FROM x.next;

            -- The links: an unwind's reopened link folds into the one the delete ended, so the link never ended. Without an unwind the
            -- ended link is live again when both ends are and nothing has linked the pair since.
            DELETE FROM "NodeReferences" WHERE "Id" IN (SELECT reopened FROM reunion_purge_links WHERE reopened IS NOT NULL);
            UPDATE "NodeReferences" l SET "ValidTo" = k.reopened_to, "EndedBy" = k.reopened_by
            FROM reunion_purge_links k WHERE l."Id" = k.id AND k.reopened IS NOT NULL;
            UPDATE "NodeReferences" l SET "ValidTo" = NULL, "EndedBy" = NULL
            FROM reunion_purge_links k
            WHERE l."Id" = k.id AND k.reopened IS NULL
              AND NOT EXISTS (SELECT 1 FROM "NodeReferences" o
                              WHERE o."SourceNodeId" = l."SourceNodeId" AND o."TargetNodeId" = l."TargetNodeId"
                                AND o."ReferenceTypeId" = l."ReferenceTypeId" AND o."Id" <> l."Id"
                                AND (o."ValidTo" IS NULL OR o."ValidFrom" >= l."ValidTo"))
              AND NOT EXISTS (SELECT 1 FROM "NodeRevisions" r
                              WHERE r."NodeId" IN (l."SourceNodeId", l."TargetNodeId") AND r."ValidTo" IS NULL AND r."IsDeleted");

            SELECT count(*) INTO v_skipped FROM reunion_purge WHERE skip;
            RETURN QUERY SELECT v_node_revisions, v_document_revisions, v_nodes, v_skipped;
        END
        $fn$;
        """;

    /// <summary>Puts the first purge function back (the <c>AgentUnwindFixes</c> migration's Down); its grants stay.</summary>
    public static string UnwindFixesDown() => "CREATE OR REPLACE " + PurgeV1;
}
