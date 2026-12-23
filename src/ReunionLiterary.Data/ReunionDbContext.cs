using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data;

/// <summary>
/// The provider-neutral EF Core model (Appendix A). Each provider has a subclass in its own
/// project (<c>SqliteReunionDbContext</c>, <c>PostgresReunionDbContext</c>) that adds its
/// differences and owns its migrations (R-14).
/// </summary>
/// <remarks>
/// Table and column names are EF's defaults (PascalCase) on both providers, so raw SQL such as
/// the A.5 tree query is the same text on both: identifiers are always double-quoted.
/// </remarks>
public abstract class ReunionDbContext(DbContextOptions options) : DbContext(options)
{
    /// <summary>Index filter for "the current row" (A.3). Valid SQL on SQLite and PostgreSQL.</summary>
    internal const string CurrentRowFilter = "\"ValidTo\" IS NULL";

    public DbSet<User> Users => Set<User>();
    public DbSet<Universe> Universes => Set<Universe>();
    public DbSet<UniverseView> UniverseViews => Set<UniverseView>();
    public DbSet<NodeType> NodeTypes => Set<NodeType>();
    public DbSet<NodeTypeChildRule> NodeTypeChildRules => Set<NodeTypeChildRule>();
    public DbSet<ReferenceType> ReferenceTypes => Set<ReferenceType>();
    public DbSet<ReferenceTypeRule> ReferenceTypeRules => Set<ReferenceTypeRule>();
    public DbSet<Node> Nodes => Set<Node>();
    public DbSet<NodeRevision> NodeRevisions => Set<NodeRevision>();
    public DbSet<DocumentRevision> DocumentRevisions => Set<DocumentRevision>();
    public DbSet<DocumentVersionTag> DocumentVersionTags => Set<DocumentVersionTag>();
    public DbSet<NodeReference> NodeReferences => Set<NodeReference>();
    public DbSet<UniverseSetting> UniverseSettings => Set<UniverseSetting>();
    public DbSet<TagPaletteEntry> TagPalette => Set<TagPaletteEntry>();
    public DbSet<DocumentAutoSave> DocumentAutoSaves => Set<DocumentAutoSave>();
    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();
    public DbSet<UniverseTemplate> UniverseTemplates => Set<UniverseTemplate>();

    /// <summary>The user this context acts for (A.11), set by <see cref="SetSessionUser"/>; null until then.</summary>
    public Guid? SessionUserId { get; private set; }

    /// <summary>Whether <see cref="SessionUserId"/> is a server administrator.</summary>
    public bool SessionIsAdmin { get; private set; }

    /// <summary>
    /// Whether this context may use the database's owner role instead of the restricted application role (A.11): only for
    /// migrations, which change the schema. Nothing else sets it.
    /// </summary>
    public bool RunAsSchemaOwner { get; set; }

    /// <summary>
    /// Says who this context acts for. The PostgreSQL provider tells the database on every connection it opens, so row-level
    /// security (A.11) filters by it; SQLite ignores it. A context with no user sees nothing on the server (it fails closed).
    /// </summary>
    public void SetSessionUser(Guid? userId, bool isAdmin)
    {
        SessionUserId = userId;
        SessionIsAdmin = isAdmin;
    }

    /// <summary>
    /// The agent token this context writes for (W-14.6), or null for a person. Every node and document revision it adds is stamped with
    /// it, so no write path can forget: history shows the change as an agent's, and unwind and purge find it.
    /// </summary>
    public Guid? SessionAgentTokenId { get; set; }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampAgentRevisions();
        RefuseUnstorableText();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampAgentRevisions();
        RefuseUnstorableText();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Here, where every tracked write passes, so no service can forget it (A.4). The driver's own failure isn't one pages expect, and
    // would end the user's circuit. Writes that bypass the tracker (ExecuteUpdate) call DataException.EnsureStorable themselves.
    private void RefuseUnstorableText()
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            foreach (var property in entry.Properties.Where(p => p.Metadata.ClrType == typeof(string) && (entry.State == EntityState.Added || p.IsModified)))
            {
                DataException.EnsureStorable((string?)property.CurrentValue);
            }
        }
    }

    private void StampAgentRevisions()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State != EntityState.Added)
            {
                continue;
            }

            switch (entry.Entity)
            {
                case NodeRevision node:
                    node.AgentTokenId = SessionAgentTokenId;
                    break;
                case DocumentRevision document:
                    document.AgentTokenId = SessionAgentTokenId;
                    break;
                case IAgentLifetime row:
                    row.AgentTokenId = SessionAgentTokenId;
                    break;
            }
        }
    }

    /// <summary>
    /// The value to pass for a timestamp parameter in raw SQL. EF applies value converters to
    /// LINQ parameters but not to raw SQL parameters, so a provider that stores timestamps in
    /// its own format (SQLite) converts them here.
    /// </summary>
    protected internal virtual object ToDbTimestamp(DateTime utc) => utc;

    /// <summary>
    /// Takes the universe's write lock for the rest of the current transaction (A.1 "Concurrent
    /// writes"), so writes that check the tree before changing it run one after another. SQLite needs
    /// nothing: its write transactions already run one at a time.
    /// </summary>
    protected internal virtual Task LockUniverseAsync(Guid universeId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// How much of a universe each node type and reference type is used by, for the structure editor's confirmations and refusals
    /// (A.12). It counts rows and reads no content. PostgreSQL answers in a function that checks for itself that the caller administers
    /// the server, because the policies hide a universe's nodes and links from an administrator who has no access to it (A.11).
    /// </summary>
    protected internal virtual async Task<StructureUsage> ReadStructureUsageAsync(Guid universeId, CancellationToken ct)
    {
        var anyNodes = await Nodes.AsNoTracking().Where(n => n.UniverseId == universeId).GroupBy(n => n.NodeTypeId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct).ConfigureAwait(false);
        var liveNodes = await (
                from n in Nodes.AsNoTracking()
                join r in NodeRevisions.AsNoTracking().Current() on n.Id equals r.NodeId
                where n.UniverseId == universeId && !r.IsDeleted
                group n by n.NodeTypeId into g
                select new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct).ConfigureAwait(false);
        var rootId = await Universes.AsNoTracking().Where(u => u.Id == universeId).Select(u => u.RootNodeId).SingleAsync(ct).ConfigureAwait(false);
        var topLevel = await (
                from n in Nodes.AsNoTracking()
                join r in NodeRevisions.AsNoTracking().Current() on n.Id equals r.NodeId
                where n.UniverseId == universeId && !r.IsDeleted && r.ParentNodeId == rootId
                group n by n.NodeTypeId into g
                select new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct).ConfigureAwait(false);
        var anyLinks = await NodeReferences.AsNoTracking().Where(r => r.UniverseId == universeId).GroupBy(r => r.ReferenceTypeId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct).ConfigureAwait(false);
        var liveLinks = await NodeReferences.AsNoTracking().Current().Where(r => r.UniverseId == universeId).GroupBy(r => r.ReferenceTypeId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct).ConfigureAwait(false);
        return new StructureUsage(anyNodes, liveNodes, topLevel, anyLinks, liveLinks);
    }

    /// <summary>
    /// A transaction-scoped lock on one audience of grants: a group (<paramref name="audienceId"/>) or everyone (null). Whatever
    /// changes who is in the audience, or gives the audience its first grant, takes it before any universe lock, so the two can't
    /// each miss the other's uncommitted change and leave <c>UniverseAccess</c> stale (A.2). Always taken before universe locks.
    /// </summary>
    protected internal virtual Task LockAudienceAsync(Guid? audienceId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Locks a user's structure designs, so two saves can't both pass the limit on unused ones, and a save can't slip past the removal
    /// of the account (W-14.12).
    /// </summary>
    protected internal virtual Task LockDesignsAsync(Guid userId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Ends another account's design share codes, for a server administrator disabling it (W-14.12).</summary>
    protected internal virtual Task EndDesignSharesAsync(Guid userId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Deletes the designs of an account already marked removed in this transaction, for a server administrator (W-14.12).
    /// </summary>
    protected internal virtual Task DeleteRemovedDesignsAsync(Guid userId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// The design behind a live share code (W-14.12), which is someone else's and so hidden by row-level security: PostgreSQL reads it
    /// through a function that gives only what a copy needs. Null when no live code has this hash. Designs exist only on PostgreSQL.
    /// </summary>
    protected internal virtual Task<Services.SharedDesign?> FindSharedDesignAsync(string hash, DateTime now, CancellationToken ct) =>
        Task.FromResult<Services.SharedDesign?>(null);

    /// <summary>
    /// Search rows queued by the write in progress, written by <see cref="Services.DataServiceBase"/>'s flush just before commit
    /// (A.8). They wait because a new universe's owner can't update its rows until the access row is written, which comes after the
    /// content (A.11), and because the index is only worth writing once the whole write has succeeded.
    /// </summary>
    internal PendingSearchRows PendingSearch { get; } = new();

    /// <summary>Writes the search rows of document revisions (A.8). Never called for a universe that doesn't allow search (A.13 rule 9).</summary>
    protected internal abstract Task IndexDocumentsAsync(IReadOnlyList<DocumentIndexRow> rows, CancellationToken ct);

    /// <summary>Writes the search rows of node revisions' names and descriptions (A.8).</summary>
    protected internal abstract Task IndexNodesAsync(IReadOnlyList<NodeIndexRow> rows, CancellationToken ct);

    /// <summary>
    /// The IDs of the document revisions that match <paramref name="terms"/> in a universe, best first, at most <paramref name="limit"/>.
    /// Returns IDs only, never content (A.13 rule 3): the service loads the rows and cuts the excerpt in C#.
    /// With <paramref name="currentOnly"/> only each document's current revision is searched. <paramref name="offset"/> skips that many
    /// matches, so a caller that filters the matches can read on until it has enough; ties are ordered by ID so the pages never overlap.
    /// </summary>
    protected internal abstract Task<List<Guid>> FindDocumentRevisionsAsync(
        Guid universeId, Core.Search.SearchTerms terms, bool currentOnly, int limit, int offset, CancellationToken ct);

    /// <summary>
    /// Like <see cref="FindDocumentRevisionsAsync"/>, for node revisions' names and descriptions. Only revisions that changed the text
    /// are indexed, so the revision found may not be the node's current one; the service compares its text with the current revision's.
    /// </summary>
    protected internal abstract Task<List<Guid>> FindNodeRevisionsAsync(
        Guid universeId, Core.Search.SearchTerms terms, int limit, int offset, CancellationToken ct);

    /// <summary>
    /// Empties a universe's search index, so it can be written again (the rebuild after a change to the index text). PostgreSQL's
    /// vectors sit on the revision rows and are set to NULL; SQLite's are rows of its FTS5 tables and are deleted.
    /// </summary>
    protected internal abstract Task ClearSearchIndexAsync(Guid universeId, CancellationToken ct);

    /// <summary>Removes a universe's search rows if they live outside the tables that are deleted with it (SQLite's FTS5 tables).</summary>
    protected internal virtual Task DeleteSearchRowsAsync(Guid universeId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Deletes every row of a universe in the database itself, if the provider has to (PostgreSQL: row-level security hides the
    /// rows from an administrator who has no access, A.11). Returns false when the caller should delete them with EF queries.
    /// </summary>
    protected internal virtual Task<bool> TryDeleteUniverseRowsAsync(
        Guid universeId, string filterKey, string viewKey, string selectionPrefix, string lastUniverseKey, CancellationToken ct) =>
        Task.FromResult(false);

    /// <summary>
    /// Permanently deletes agents' revisions from <paramref name="since"/> on (W-14.7), the one exception to append-only history (A.1).
    /// Only the server has agents, so only PostgreSQL does it, in a function that checks for itself that the caller owns the universe and
    /// that a person changed none of the items it touches (they are skipped). Reads IDs and times, never content (A.13).
    /// </summary>
    protected internal virtual Task<AgentPurgeCounts> PurgeAgentRevisionsAsync(Guid universeId, DateTime since, CancellationToken ct) =>
        throw new DataException(DataErrorCode.Invalid, "Only the server has agents, so only the server can purge their changes.");

    /// <summary>
    /// Whether a failed save broke a unique index (e.g. a second current revision, R-04). A primary-key
    /// collision is not included: it means a bug, not someone else's edit.
    /// </summary>
    protected internal abstract bool IsUniqueViolation(DbUpdateException exception);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        ConfigureIdentity(modelBuilder);
        ConfigureStructure(modelBuilder);
        ConfigureContent(modelBuilder);
        ConfigureUnversioned(modelBuilder);

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            // IDs are UUIDv7 made by the app (A.1), never by the database.
            entity.FindPrimaryKey()?.Properties.Single().ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;

            // Nothing user-visible is ever hard-deleted (A.1), so no cascades.
            foreach (var foreignKey in entity.GetForeignKeys())
            {
                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }
    }

    private static void ConfigureIdentity(ModelBuilder model)
    {
        model.Entity<User>().ToTable("Users");

        model.Entity<Universe>(e =>
        {
            e.ToTable("Universes");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ArchivedBy);
            e.HasIndex(x => x.RootNodeId).IsUnique();
        });
    }

    private static void ConfigureStructure(ModelBuilder model)
    {
        model.Entity<UniverseView>(e =>
        {
            e.ToTable("UniverseViews");
            InUniverse(e);
            PrincipalInUniverse(e);
            SameUniverse<UniverseView, ReferenceType>(e, nameof(UniverseView.FilterReferenceTypeId));
            e.HasIndex(x => new { x.UniverseId, x.Key }).IsUnique();
        });

        model.Entity<NodeType>(e =>
        {
            e.ToTable("NodeTypes");
            InUniverse(e);
            PrincipalInUniverse(e);
            SameUniverse<NodeType, UniverseView>(e, nameof(NodeType.ViewId));
            e.HasIndex(x => new { x.UniverseId, x.SystemKey }).IsUnique().HasFilter("\"SystemKey\" IS NOT NULL");
            e.HasIndex(x => new { x.UniverseId, x.Key }).IsUnique();
            e.HasIndex(x => x.ViewId);
        });

        model.Entity<NodeTypeChildRule>(e =>
        {
            e.ToTable("NodeTypeChildRules");
            InUniverse(e);
            SameUniverse<NodeTypeChildRule, NodeType>(e, nameof(NodeTypeChildRule.ParentNodeTypeId));
            SameUniverse<NodeTypeChildRule, NodeType>(e, nameof(NodeTypeChildRule.ChildNodeTypeId));
            e.HasIndex(x => new { x.ParentNodeTypeId, x.ChildNodeTypeId }).IsUnique();
        });

        model.Entity<ReferenceType>(e =>
        {
            e.ToTable("ReferenceTypes");
            InUniverse(e);
            PrincipalInUniverse(e);
            e.HasIndex(x => new { x.UniverseId, x.SystemKey }).IsUnique().HasFilter("\"SystemKey\" IS NOT NULL");
            e.HasIndex(x => new { x.UniverseId, x.Key }).IsUnique();
        });

        model.Entity<ReferenceTypeRule>(e =>
        {
            e.ToTable("ReferenceTypeRules");
            InUniverse(e);
            SameUniverse<ReferenceTypeRule, ReferenceType>(e, nameof(ReferenceTypeRule.ReferenceTypeId));
            SameUniverse<ReferenceTypeRule, NodeType>(e, nameof(ReferenceTypeRule.SourceNodeTypeId));
            SameUniverse<ReferenceTypeRule, NodeType>(e, nameof(ReferenceTypeRule.TargetNodeTypeId));
        });
    }

    private static void ConfigureContent(ModelBuilder model)
    {
        model.Entity<Node>(e =>
        {
            e.ToTable("Nodes");
            InUniverse(e);
            PrincipalInUniverse(e);
            SameUniverse<Node, NodeType>(e, nameof(Node.NodeTypeId));
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy);
            e.HasIndex(x => new { x.UniverseId, x.NodeTypeId });
        });

        model.Entity<NodeRevision>(e =>
        {
            e.ToTable("NodeRevisions");
            InUniverse(e);
            SameUniverse<NodeRevision, Node>(e, nameof(NodeRevision.NodeId));
            SameUniverse<NodeRevision, Node>(e, nameof(NodeRevision.ParentNodeId));
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);
            // Exactly one current revision per node; also the optimistic-concurrency guard (R-04).
            e.HasIndex(x => x.NodeId).IsUnique().HasFilter(CurrentRowFilter).HasDatabaseName("IX_NodeRevisions_NodeId_Current");
            e.HasIndex(x => new { x.NodeId, x.ValidFrom });

            // Agent revisions (W-14.6), found by unwind and purge; people's revisions (null) aren't in it.
            e.HasIndex(x => new { x.UniverseId, x.AgentTokenId, x.ValidFrom }).HasFilter("\"AgentTokenId\" IS NOT NULL")
                .HasDatabaseName("IX_NodeRevisions_Agent");
            e.HasIndex(x => new { x.ParentNodeId, x.ValidTo });
            e.HasIndex(x => new { x.UniverseId, x.ValidTo });
        });

        model.Entity<DocumentRevision>(e =>
        {
            e.ToTable("DocumentRevisions");
            InUniverse(e);
            PrincipalInUniverse(e);
            SameUniverse<DocumentRevision, Node>(e, nameof(DocumentRevision.NodeId));
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);
            e.HasIndex(x => x.NodeId).IsUnique().HasFilter(CurrentRowFilter).HasDatabaseName("IX_DocumentRevisions_NodeId_Current");
            e.HasIndex(x => new { x.NodeId, x.ValidFrom });
            e.HasIndex(x => new { x.UniverseId, x.AgentTokenId, x.ValidFrom }).HasFilter("\"AgentTokenId\" IS NOT NULL")
                .HasDatabaseName("IX_DocumentRevisions_Agent");
            e.HasIndex(x => new { x.UniverseId, x.ValidTo });
        });

        model.Entity<DocumentVersionTag>(e =>
        {
            e.ToTable("DocumentVersionTags");
            InUniverse(e);
            SameUniverse<DocumentVersionTag, DocumentRevision>(e, nameof(DocumentVersionTag.DocumentRevisionId));
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);
            e.HasIndex(x => x.DocumentRevisionId).IsUnique().HasFilter(CurrentRowFilter).HasDatabaseName("IX_DocumentVersionTags_DocumentRevisionId_Current");
            e.HasIndex(x => x.UniverseId);
        });

        model.Entity<NodeReference>(e =>
        {
            e.ToTable("NodeReferences");
            InUniverse(e);
            SameUniverse<NodeReference, Node>(e, nameof(NodeReference.SourceNodeId));
            SameUniverse<NodeReference, Node>(e, nameof(NodeReference.TargetNodeId));
            SameUniverse<NodeReference, ReferenceType>(e, nameof(NodeReference.ReferenceTypeId));
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EndedBy);
            // Not unique: a timed type allows a pair to be linked again for another period, and the dates are content that may be
            // encrypted (A.13), so ReferenceService enforces "no live duplicate" under the universe lock.
            e.HasIndex(x => new { x.SourceNodeId, x.TargetNodeId, x.ReferenceTypeId }).HasFilter(CurrentRowFilter)
                .HasDatabaseName("IX_NodeReferences_Source_Target_Type_Current");
            e.HasIndex(x => new { x.SourceNodeId, x.ValidTo });
            e.HasIndex(x => new { x.TargetNodeId, x.ValidTo });
            e.HasIndex(x => new { x.UniverseId, x.ValidTo });
        });

        model.Entity<UniverseSetting>(e =>
        {
            e.ToTable("UniverseSettings");
            InUniverse(e);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);
            e.HasIndex(x => new { x.UniverseId, x.Key }).IsUnique().HasFilter(CurrentRowFilter).HasDatabaseName("IX_UniverseSettings_UniverseId_Key_Current");
        });

        model.Entity<TagPaletteEntry>(e =>
        {
            e.ToTable("TagPalette");
            InUniverse(e);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);
            e.HasIndex(x => new { x.UniverseId, x.Slot }).IsUnique().HasFilter(CurrentRowFilter).HasDatabaseName("IX_TagPalette_UniverseId_Slot_Current");
        });
    }

    private static void ConfigureUnversioned(ModelBuilder model)
    {
        model.Entity<DocumentAutoSave>(e =>
        {
            e.ToTable("DocumentAutoSaves");
            InUniverse(e);
            SameUniverse<DocumentAutoSave, Node>(e, nameof(DocumentAutoSave.NodeId));
            SameUniverse<DocumentAutoSave, DocumentRevision>(e, nameof(DocumentAutoSave.BaseDocumentRevisionId));
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasIndex(x => new { x.NodeId, x.UserId }).IsUnique();
            e.HasIndex(x => x.UniverseId);
        });

        model.Entity<UserPreference>(e =>
        {
            e.ToTable("UserPreferences");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasIndex(x => new { x.UserId, x.Key }).IsUnique();
        });

        model.Entity<UniverseTemplate>(e =>
        {
            e.ToTable("UniverseTemplates");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy);
            e.HasIndex(x => x.Key).IsUnique().HasFilter("\"Key\" IS NOT NULL");
        });
    }

    /// <summary>
    /// Makes <c>(UniverseId, Id)</c> an alternate key, so rows in the same universe can point at this
    /// one with a composite foreign key (A.3 "Same-universe constraints").
    /// </summary>
    private static void PrincipalInUniverse<T>(EntityTypeBuilder<T> entity)
        where T : class
    {
        entity.HasAlternateKey("UniverseId", "Id");
    }

    /// <summary>
    /// A foreign key that includes <c>UniverseId</c>, so the database refuses a row that points into
    /// another universe or whose <c>UniverseId</c> copy disagrees with its target's (A.3). RLS filters on
    /// those copies (A.11), so they must not rely on the app alone. A nullable <paramref name="foreignKey"/>
    /// still works: a foreign key with a NULL column isn't checked.
    /// </summary>
    private static void SameUniverse<TDependent, TPrincipal>(EntityTypeBuilder<TDependent> entity, string foreignKey)
        where TDependent : class
        where TPrincipal : class
    {
        entity.HasOne<TPrincipal>().WithMany().HasForeignKey("UniverseId", foreignKey).HasPrincipalKey("UniverseId", "Id");
    }

    /// <summary>The <c>UniverseId</c> foreign key every universe-scoped table has (R-03).</summary>
    private static void InUniverse<T>(EntityTypeBuilder<T> entity)
        where T : class
    {
        entity.HasOne<Universe>().WithMany().HasForeignKey("UniverseId");
    }
}

/// <summary>One document revision's text for the search index (A.8).</summary>
public readonly record struct DocumentIndexRow(Guid RevisionId, Guid NodeId, Guid UniverseId, string PlainText);

/// <summary>One node revision's name and description for the search index (A.8).</summary>
public readonly record struct NodeIndexRow(Guid RevisionId, Guid NodeId, Guid UniverseId, string Name, string Description);

/// <summary>The search rows a write has queued (see <see cref="ReunionDbContext.PendingSearch"/>).</summary>
internal sealed class PendingSearchRows
{
    public List<DocumentIndexRow> Documents { get; } = [];
    public List<NodeIndexRow> Nodes { get; } = [];

    public bool IsEmpty => Documents.Count == 0 && Nodes.Count == 0;

    public void Clear()
    {
        Documents.Clear();
        Nodes.Clear();
    }
}

/// <summary>Row counts per node type and reference type in one universe (see <see cref="ReunionDbContext.ReadStructureUsageAsync"/>).</summary>
/// <param name="AnyNodes">Nodes of the type, deleted ones too.</param>
/// <param name="LiveNodes">Nodes that aren't deleted.</param>
/// <param name="TopLevelNodes">Live nodes directly under the universe's root, which only a view can reach.</param>
/// <param name="AnyLinks">Links of the type, ended ones too.</param>
/// <param name="LiveLinks">Links that haven't ended.</param>
public sealed record StructureUsage(
    IReadOnlyDictionary<Guid, int> AnyNodes,
    IReadOnlyDictionary<Guid, int> LiveNodes,
    IReadOnlyDictionary<Guid, int> TopLevelNodes,
    IReadOnlyDictionary<Guid, int> AnyLinks,
    IReadOnlyDictionary<Guid, int> LiveLinks);

/// <summary>What a purge of agent revisions removed, and how many items it left alone (W-14.7).</summary>
public sealed class AgentPurgeCounts
{
    public int NodeRevisions { get; set; }
    public int DocumentRevisions { get; set; }
    public int Nodes { get; set; }
    public int Skipped { get; set; }
    public int Links { get; set; }
    public int Labels { get; set; }
}
