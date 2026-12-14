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
    /// A transaction-scoped lock on one audience of grants: a group (<paramref name="audienceId"/>) or everyone (null). Whatever
    /// changes who is in the audience, or gives the audience its first grant, takes it before any universe lock, so the two can't
    /// each miss the other's uncommitted change and leave <c>UniverseAccess</c> stale (A.2). Always taken before universe locks.
    /// </summary>
    protected internal virtual Task LockAudienceAsync(Guid? audienceId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Deletes every row of a universe in the database itself, if the provider has to (PostgreSQL: row-level security hides the
    /// rows from an administrator who has no access, A.11). Returns false when the caller should delete them with EF queries.
    /// </summary>
    protected internal virtual Task<bool> TryDeleteUniverseRowsAsync(
        Guid universeId, string filterKey, string viewKey, string selectionPrefix, string lastUniverseKey, CancellationToken ct) =>
        Task.FromResult(false);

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
            e.HasIndex(x => new { x.SourceNodeId, x.TargetNodeId, x.ReferenceTypeId }).IsUnique().HasFilter(CurrentRowFilter)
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
