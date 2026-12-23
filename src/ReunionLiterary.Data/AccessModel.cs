using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data;

/// <summary>
/// The server-only part of the model (A.2 "Access control"). The PostgreSQL context calls <see cref="Configure"/>;
/// the SQLite context doesn't, so the local apps' databases never get these tables (A.10).
/// </summary>
public static class AccessModel
{
    /// <summary>The shadow property of <see cref="User"/> that marks a removed account (PostgreSQL only).</summary>
    public const string RetiredAt = "RetiredAt";

    /// <summary>Adds the access-control entities to the model.</summary>
    public static void Configure(ModelBuilder model)
    {
        ArgumentNullException.ThrowIfNull(model);

        model.Entity<Group>(e =>
        {
            e.ToTable("Groups");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy);
            e.HasIndex(x => x.Name).IsUnique();
        });

        model.Entity<GroupMembership>(e =>
        {
            e.ToTable("GroupMemberships");
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);
            e.HasIndex(x => new { x.GroupId, x.UserId }).IsUnique().HasFilter(ReunionDbContext.CurrentRowFilter)
                .HasDatabaseName("IX_GroupMemberships_GroupId_UserId_Current");
            e.HasIndex(x => x.UserId);
        });

        model.Entity<UniverseGrant>(e =>
        {
            e.ToTable("UniverseGrants");
            e.HasOne<Universe>().WithMany().HasForeignKey(x => x.UniverseId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);

            // One current grant per audience (Everyone has no AudienceId: NULLs differ in a unique index, so it gets its own).
            e.HasIndex(x => new { x.UniverseId, x.AudienceType, x.AudienceId }).IsUnique()
                .HasFilter("\"ValidTo\" IS NULL AND \"AudienceId\" IS NOT NULL").HasDatabaseName("IX_UniverseGrants_Audience_Current");
            e.HasIndex(x => new { x.UniverseId, x.AudienceType }).IsUnique()
                .HasFilter("\"ValidTo\" IS NULL AND \"AudienceId\" IS NULL").HasDatabaseName("IX_UniverseGrants_Everyone_Current");
            e.HasIndex(x => new { x.AudienceType, x.AudienceId, x.ValidTo });
        });

        model.Entity<UniverseAccessRow>(e =>
        {
            e.ToTable("UniverseAccess");
            e.HasKey(x => new { x.UserId, x.UniverseId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<Universe>().WithMany().HasForeignKey(x => x.UniverseId);
            e.HasIndex(x => x.UniverseId);
        });

        model.Entity<UniverseOwnerChange>(e =>
        {
            e.ToTable("UniverseOwnerChanges");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.PreviousOwnerId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.NewOwnerId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ChangedBy);
            e.HasIndex(x => x.UniverseId);
        });

        // An account an administrator removed (W-02.6): the row stays for attribution, but it gets no access and can't be given any.
        // A shadow property, so the local apps' Users table is unchanged.
        model.Entity<User>().Property<DateTime?>(RetiredAt);

        model.Entity<Invite>(e =>
        {
            e.ToTable("Invites");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UsedBy);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.TargetUserId);
            e.HasIndex(x => x.TokenHash).IsUnique();
        });

        model.Entity<ServerSetting>(e =>
        {
            e.ToTable("ServerSettings");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);
            e.HasIndex(x => x.Key).IsUnique().HasFilter(ReunionDbContext.CurrentRowFilter).HasDatabaseName("IX_ServerSettings_Key_Current");
        });

        model.Entity<AgentToken>(e =>
        {
            e.ToTable("AgentTokens");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RevokedBy);
            e.HasIndex(x => x.TokenHash).IsUnique();
        });

        model.Entity<UniverseAgentAccess>(e =>
        {
            e.ToTable("UniverseAgentAccess");
            e.HasOne<Universe>().WithMany().HasForeignKey(x => x.UniverseId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EditedBy);
            e.HasIndex(x => x.UniverseId).IsUnique().HasFilter(ReunionDbContext.CurrentRowFilter).HasDatabaseName("IX_UniverseAgentAccess_Current");
            e.HasIndex(x => new { x.State, x.ValidTo });
        });

        model.Entity<AgentPurge>(e =>
        {
            e.ToTable("AgentPurges");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.PurgedBy);
            e.HasIndex(x => x.UniverseId);
        });

        model.Entity<StructureDesign>(e =>
        {
            e.ToTable("StructureDesigns");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasIndex(x => new { x.UserId, x.UsedAt });
            e.HasIndex(x => x.ShareHash).IsUnique(); // what a share code is looked up by
        });

        // The same rules as the shared model: app-made IDs (A.1), and no cascades (nothing user-visible is hard-deleted).
        foreach (var entity in model.Model.GetEntityTypes().Where(t => t.ClrType.Namespace == typeof(Group).Namespace && IsAccessEntity(t.ClrType)))
        {
            if (entity.FindPrimaryKey() is { Properties.Count: 1 } key)
            {
                key.Properties[0].ValueGenerated = ValueGenerated.Never;
            }

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }
    }

    private static bool IsAccessEntity(Type type) =>
        type == typeof(Group) || type == typeof(GroupMembership) || type == typeof(UniverseGrant)
        || type == typeof(UniverseAccessRow) || type == typeof(UniverseOwnerChange) || type == typeof(Invite) || type == typeof(ServerSetting)
        || type == typeof(AgentToken) || type == typeof(UniverseAgentAccess) || type == typeof(AgentPurge)
        || type == typeof(StructureDesign);
}
