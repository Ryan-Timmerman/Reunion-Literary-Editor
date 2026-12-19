namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// The hand-written part of the <c>AgentLinksAndLabels</c> migration (W-14.6, W-14.7): links and version labels carry the agent that wrote
/// or ended them, and purge covers them. A row that ends is only marked, never rewritten.
/// </summary>
internal static class AgentLinksSql
{
    /// <summary>
    /// Marks what agents did before the columns existed, as far as the revisions show it: links an agent's delete ended (closed at its
    /// tombstone's time, A.4) and links an unwind started again (at its revisions' time). Then purge as rebuilt: agents' links and labels
    /// go (with an unwind's rows that put them back), and what agents ended is live again. It compares stored values as they are (A.13).
    /// The function's columns changed, so it is dropped and made again with its grants.
    /// </summary>
    public static string Up() => """
        UPDATE "NodeReferences" l SET "EndedByAgentTokenId" = r."AgentTokenId"
        FROM "NodeRevisions" r
        WHERE l."ValidTo" IS NOT NULL AND r."IsDeleted" AND r."AgentTokenId" IS NOT NULL AND r."ValidFrom" = l."ValidTo"
          AND r."NodeId" IN (l."SourceNodeId", l."TargetNodeId");

        UPDATE "NodeReferences" l SET "IsAgentUndo" = true
        WHERE EXISTS (SELECT 1 FROM "NodeRevisions" u WHERE u."NodeId" IN (l."SourceNodeId", l."TargetNodeId") AND u."IsAgentUndo"
                        AND u."ValidFrom" = l."ValidFrom");

        DROP FUNCTION reunion_purge_agent_revisions(uuid, timestamptz);

        CREATE FUNCTION reunion_purge_agent_revisions(p_universe uuid, p_since timestamptz)
        RETURNS TABLE (out_node_revisions integer, out_document_revisions integer, out_nodes integer, out_skipped integer, out_links integer, out_labels integer)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
        DECLARE
            v_node_revisions integer;
            v_document_revisions integer;
            v_nodes integer;
            v_skipped integer;
            v_rows integer;
            v_links integer;
            v_labels integer;
            v_kept_links integer;
            v_row record;
            v_copy record;
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM "UniverseAccess" WHERE "UniverseId" = p_universe AND "UserId" = reunion_uid() AND "Role" = 4) THEN
                RAISE EXCEPTION 'Only the universe''s owner can purge agents'' changes.' USING ERRCODE = '42501';
            END IF;

            PERFORM pg_advisory_xact_lock(reunion_lock_key(p_universe));
            DROP TABLE IF EXISTS pg_temp.reunion_purge;
            DROP TABLE IF EXISTS pg_temp.reunion_purge_nodes;
            DROP TABLE IF EXISTS pg_temp.reunion_purge_docs;
            DROP TABLE IF EXISTS pg_temp.reunion_purge_links;
            DROP TABLE IF EXISTS pg_temp.reunion_purge_labels;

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

            -- Links and labels first: what agents added goes, which can free an item an agent made. An agent's link a person then changed
            -- the dates of stays (their row builds on it), with the rows that led to it.
            CREATE TEMP TABLE reunion_purge_links ON COMMIT DROP AS
                SELECT "Id" AS id, "SourceNodeId" AS source, "TargetNodeId" AS target, "ReferenceTypeId" AS type, "StartText" AS starts,
                       "EndText" AS ends, "ValidFrom" AS valid_from, "ValidTo" AS valid_to, false AS built_on
                FROM "NodeReferences" WHERE "UniverseId" = p_universe AND "AgentTokenId" IS NOT NULL AND "ValidFrom" >= p_since;

            UPDATE reunion_purge_links k SET built_on = true
            WHERE EXISTS (SELECT 1 FROM "NodeReferences" o
                          WHERE o."SourceNodeId" = k.source AND o."TargetNodeId" = k.target AND o."ReferenceTypeId" = k.type
                            AND o."ValidFrom" = k.valid_to AND o."AgentTokenId" IS NULL AND NOT o."IsAgentUndo");
            GET DIAGNOSTICS v_kept_links = ROW_COUNT;
            LOOP
                UPDATE reunion_purge_links k SET built_on = true
                WHERE NOT k.built_on AND EXISTS (SELECT 1 FROM reunion_purge_links n
                    WHERE n.built_on AND n.source = k.source AND n.target = k.target AND n.type = k.type AND n.valid_from = k.valid_to);
                GET DIAGNOSTICS v_rows = ROW_COUNT;
                EXIT WHEN v_rows = 0;
            END LOOP;

            -- With them, the rows an unwind wrote that put an agent's link back (not those that put a person's back).
            DELETE FROM "NodeReferences" u
            WHERE u."UniverseId" = p_universe AND u."IsAgentUndo" AND u."ValidFrom" >= p_since
              AND EXISTS (SELECT 1 FROM reunion_purge_links k WHERE NOT k.built_on AND k.source = u."SourceNodeId" AND k.target = u."TargetNodeId"
                            AND k.type = u."ReferenceTypeId" AND k.starts = u."StartText" AND k.ends = u."EndText")
              AND NOT EXISTS (SELECT 1 FROM "NodeReferences" m WHERE m."SourceNodeId" = u."SourceNodeId" AND m."TargetNodeId" = u."TargetNodeId"
                            AND m."ReferenceTypeId" = u."ReferenceTypeId" AND m."StartText" = u."StartText" AND m."EndText" = u."EndText"
                            AND m."AgentTokenId" IS NULL AND NOT m."IsAgentUndo" AND m."ValidFrom" < u."ValidFrom");
            GET DIAGNOSTICS v_links = ROW_COUNT;
            DELETE FROM "NodeReferences" WHERE "Id" IN (SELECT id FROM reunion_purge_links WHERE NOT built_on);
            GET DIAGNOSTICS v_rows = ROW_COUNT;
            v_links := v_links + v_rows;

            CREATE TEMP TABLE reunion_purge_labels ON COMMIT DROP AS
                SELECT "Id" AS id, "DocumentRevisionId" AS revision, "Text" AS label FROM "DocumentVersionTags"
                WHERE "UniverseId" = p_universe AND "AgentTokenId" IS NOT NULL AND "ValidFrom" >= p_since;

            DELETE FROM "DocumentVersionTags" u
            WHERE u."UniverseId" = p_universe AND u."IsAgentUndo" AND u."ValidFrom" >= p_since
              AND EXISTS (SELECT 1 FROM reunion_purge_labels k WHERE k.revision = u."DocumentRevisionId" AND k.label = u."Text")
              AND NOT EXISTS (SELECT 1 FROM "DocumentVersionTags" m WHERE m."DocumentRevisionId" = u."DocumentRevisionId" AND m."Text" = u."Text"
                            AND m."AgentTokenId" IS NULL AND NOT m."IsAgentUndo" AND m."ValidFrom" < u."ValidFrom");
            GET DIAGNOSTICS v_labels = ROW_COUNT;
            DELETE FROM "DocumentVersionTags" WHERE "Id" IN (SELECT id FROM reunion_purge_labels);
            GET DIAGNOSTICS v_rows = ROW_COUNT;
            v_labels := v_labels + v_rows;

            UPDATE reunion_purge p SET skip = true
            WHERE EXISTS (SELECT 1 FROM "NodeRevisions" r WHERE r."NodeId" = p.id AND r."ValidFrom" > p.node_first
                            AND r."AgentTokenId" IS NULL AND NOT r."IsAgentUndo")
               OR EXISTS (SELECT 1 FROM "DocumentRevisions" d WHERE d."NodeId" = p.id AND d."ValidFrom" > p.doc_first
                            AND d."AgentTokenId" IS NULL AND NOT d."IsAgentUndo")
               OR EXISTS (SELECT 1 FROM "DocumentVersionTags" t JOIN reunion_purge_docs x ON x.id = t."DocumentRevisionId"
                          WHERE x.node = p.id AND t."AgentTokenId" IS NULL AND NOT t."IsAgentUndo")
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

            -- What agents ended (a link or label they removed or replaced, and links their deletes ended) never ended. A row an unwind wrote to
            -- put it back folds into it; without one it is live again when nothing has taken its place. Newest first, so a row put back
            -- and removed again folds in turn.
            FOR v_row IN
                SELECT * FROM "NodeReferences" WHERE "UniverseId" = p_universe AND "EndedByAgentTokenId" IS NOT NULL AND "ValidTo" >= p_since
                ORDER BY "ValidFrom" DESC
            LOOP
                SELECT * INTO v_copy FROM "NodeReferences" o
                WHERE o."SourceNodeId" = v_row."SourceNodeId" AND o."TargetNodeId" = v_row."TargetNodeId"
                  AND o."ReferenceTypeId" = v_row."ReferenceTypeId" AND o."StartText" = v_row."StartText" AND o."EndText" = v_row."EndText"
                  AND o."IsAgentUndo" AND o."ValidFrom" >= v_row."ValidTo"
                ORDER BY o."ValidFrom" LIMIT 1;
                IF FOUND THEN
                    DELETE FROM "NodeReferences" WHERE "Id" = v_copy."Id";
                    UPDATE "NodeReferences" SET "ValidTo" = v_copy."ValidTo", "EndedBy" = v_copy."EndedBy",
                        "EndedByAgentTokenId" = v_copy."EndedByAgentTokenId", "IsEndedByAgentUndo" = v_copy."IsEndedByAgentUndo"
                    WHERE "Id" = v_row."Id";
                ELSE
                    UPDATE "NodeReferences" l SET "ValidTo" = NULL, "EndedBy" = NULL, "EndedByAgentTokenId" = NULL, "IsEndedByAgentUndo" = false
                    WHERE l."Id" = v_row."Id"
                      AND NOT EXISTS (SELECT 1 FROM "NodeReferences" o
                                      WHERE o."SourceNodeId" = l."SourceNodeId" AND o."TargetNodeId" = l."TargetNodeId"
                                        AND o."ReferenceTypeId" = l."ReferenceTypeId" AND o."Id" <> l."Id"
                                        AND (o."ValidFrom" = l."ValidTo"
                                             OR (o."StartText" = l."StartText" AND (o."ValidTo" IS NULL OR o."ValidFrom" >= l."ValidTo"))))
                      AND NOT EXISTS (SELECT 1 FROM "NodeRevisions" r
                                      WHERE r."NodeId" IN (l."SourceNodeId", l."TargetNodeId") AND r."ValidTo" IS NULL AND r."IsDeleted");
                END IF;
            END LOOP;

            FOR v_row IN
                SELECT * FROM "DocumentVersionTags" WHERE "UniverseId" = p_universe AND "EndedByAgentTokenId" IS NOT NULL AND "ValidTo" >= p_since
                ORDER BY "ValidFrom" DESC
            LOOP
                SELECT * INTO v_copy FROM "DocumentVersionTags" o
                WHERE o."DocumentRevisionId" = v_row."DocumentRevisionId" AND o."Text" = v_row."Text" AND o."IsAgentUndo"
                  AND o."ValidFrom" >= v_row."ValidTo"
                ORDER BY o."ValidFrom" LIMIT 1;
                IF FOUND THEN
                    DELETE FROM "DocumentVersionTags" WHERE "Id" = v_copy."Id";
                    UPDATE "DocumentVersionTags" SET "ValidTo" = v_copy."ValidTo", "EndedByAgentTokenId" = v_copy."EndedByAgentTokenId",
                        "IsEndedByAgentUndo" = v_copy."IsEndedByAgentUndo"
                    WHERE "Id" = v_row."Id";
                ELSE
                    UPDATE "DocumentVersionTags" l SET "ValidTo" = NULL, "EndedByAgentTokenId" = NULL, "IsEndedByAgentUndo" = false
                    WHERE l."Id" = v_row."Id"
                      AND NOT EXISTS (SELECT 1 FROM "DocumentVersionTags" o
                                      WHERE o."DocumentRevisionId" = l."DocumentRevisionId" AND o."Id" <> l."Id"
                                        AND (o."ValidTo" IS NULL OR o."ValidFrom" >= l."ValidTo"));
                END IF;
            END LOOP;

            SELECT count(*) INTO v_skipped FROM reunion_purge WHERE skip;
            RETURN QUERY SELECT v_node_revisions, v_document_revisions, v_nodes, v_skipped + v_kept_links, v_links, v_labels;
        END
        $fn$;

        REVOKE EXECUTE ON FUNCTION reunion_purge_agent_revisions(uuid, timestamptz) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_purge_agent_revisions(uuid, timestamptz) TO reunion_app;
        """;

    /// <summary>Puts the purge function of the <c>AgentUnwindFixes</c> migration back.</summary>
    public static string Down() => "DROP FUNCTION reunion_purge_agent_revisions(uuid, timestamptz);\n" + AgentAccessSql.UnwindFixesUp() + """

        REVOKE EXECUTE ON FUNCTION reunion_purge_agent_revisions(uuid, timestamptz) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_purge_agent_revisions(uuid, timestamptz) TO reunion_app;
        """;
}
