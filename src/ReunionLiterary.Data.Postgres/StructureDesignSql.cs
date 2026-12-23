namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// The hand-written part of the <c>StructureDesigns</c> migration (W-14.12): row-level security (A.11: a new table gets its policy in the
/// same migration). A design is its owner's private draft: nobody else reads or writes it, administrators included, and never the guest.
/// The app role's privileges come from the default privileges the first migration set, and dropping the table drops the policies.
/// There are three ways past the policies. <c>reunion_redeem_design_code</c>: whoever is signed in and knows a live share code gets the
/// name, description and structure of that design, and nothing else. <c>reunion_end_design_shares</c> and
/// <c>reunion_delete_removed_designs</c>: a server administrator disabling an account ends its codes, and removing one deletes its
/// designs; neither shows anything.
/// </summary>
internal static class StructureDesignSql
{
    private const string Own = "\"UserId\" = reunion_uid() AND \"UserId\" <> '00000000-0000-7000-8000-000000000001'::uuid";

    public static string Up() => $"""
        ALTER TABLE "StructureDesigns" ENABLE ROW LEVEL SECURITY;
        CREATE POLICY rl_read ON "StructureDesigns" FOR SELECT USING ({Own});
        CREATE POLICY rl_insert ON "StructureDesigns" FOR INSERT WITH CHECK ({Own});
        CREATE POLICY rl_update ON "StructureDesigns" FOR UPDATE USING ({Own}) WITH CHECK ({Own});
        CREATE POLICY rl_delete ON "StructureDesigns" FOR DELETE USING ({Own});

        CREATE FUNCTION reunion_redeem_design_code(p_hash text, p_now timestamptz)
        RETURNS TABLE (out_name text, out_description text, out_definition text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
            SELECT d."Name", d."Description", d."Definition" FROM "StructureDesigns" d
            WHERE d."ShareHash" = p_hash AND d."ShareExpiresAt" > p_now AND d."UsedAt" IS NULL
              AND reunion_uid() IS NOT NULL AND reunion_uid() <> '00000000-0000-7000-8000-000000000001'::uuid
        $fn$;
        REVOKE EXECUTE ON FUNCTION reunion_redeem_design_code(text, timestamptz) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_redeem_design_code(text, timestamptz) TO reunion_app;

        CREATE FUNCTION reunion_end_design_shares(p_user uuid) RETURNS void
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
        BEGIN
            IF NOT reunion_is_admin() THEN
                RAISE EXCEPTION 'Only a server administrator can end another account''s share codes.' USING ERRCODE = '42501';
            END IF;
            UPDATE "StructureDesigns" SET "ShareHash" = NULL, "ShareExpiresAt" = NULL WHERE "UserId" = p_user;
        END
        $fn$;
        REVOKE EXECUTE ON FUNCTION reunion_end_design_shares(uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_end_design_shares(uuid) TO reunion_app;

        CREATE FUNCTION reunion_delete_removed_designs(p_user uuid) RETURNS void
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
        BEGIN
            -- The account must already be marked removed, which the removal does in this same transaction.
            IF NOT reunion_is_admin() OR NOT EXISTS (SELECT 1 FROM "Users" WHERE "Id" = p_user AND "RetiredAt" IS NOT NULL) THEN
                RAISE EXCEPTION 'Only a server administrator can delete the designs of a removed account.' USING ERRCODE = '42501';
            END IF;
            DELETE FROM "StructureDesigns" WHERE "UserId" = p_user;
        END
        $fn$;
        REVOKE EXECUTE ON FUNCTION reunion_delete_removed_designs(uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION reunion_delete_removed_designs(uuid) TO reunion_app;
        """;

    public static string Down() => """
        DROP FUNCTION reunion_redeem_design_code(text, timestamptz);
        DROP FUNCTION reunion_end_design_shares(uuid);
        DROP FUNCTION reunion_delete_removed_designs(uuid);
        """;
}
