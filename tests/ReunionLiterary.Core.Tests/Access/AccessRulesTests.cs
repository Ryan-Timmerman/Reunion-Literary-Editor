using ReunionLiterary.Core.Access;

namespace ReunionLiterary.Core.Tests.Access;

/// <summary>The one effective-role rule (W-03.4).</summary>
public class AccessRulesTests
{
    private static readonly Guid Owner = Guid.CreateVersion7();
    private static readonly Guid Kid = Guid.CreateVersion7();
    private static readonly Guid Family = Guid.CreateVersion7();
    private static readonly Guid Club = Guid.CreateVersion7();

    private static EffectiveAccess Effective(Guid user, IEnumerable<GrantEntry> grants, params Guid[] groups) =>
        AccessRules.Effective(Owner, user, grants, groups.ToHashSet());

    private static GrantEntry ToGroup(Guid group, UniverseRole role) => new(GrantAudienceType.Group, group, role);

    private static GrantEntry ToUser(Guid user, UniverseRole role) => new(GrantAudienceType.User, user, role);

    private static GrantEntry ToEveryone(UniverseRole role) => new(GrantAudienceType.Everyone, null, role);

    [Fact]
    public void The_guest_gets_only_Viewer_from_a_global_grant_whatever_else_says_W_03_5()
    {
        var guest = GuestAccount.UserId;
        GrantEntry[] more = [ToUser(guest, UniverseRole.Manager), ToGroup(Family, UniverseRole.Editor), ToEveryone(UniverseRole.Editor)];

        // Its own grant, a group it is in and Everyone's give it nothing; nor does owning the universe.
        Assert.Equal(EffectiveAccess.None, Effective(guest, more, Family));
        Assert.Equal(EffectiveAccess.None, AccessRules.Effective(guest, guest, more, new HashSet<Guid> { Family }));

        // A global grant gives it Viewer and no more, even with all the rest.
        var global = new GrantEntry(GrantAudienceType.Global, null, UniverseRole.Viewer);
        foreach (var owner in new[] { Owner, guest })
        {
            var result = AccessRules.Effective(owner, guest, [.. more, global], new HashSet<Guid> { Family });
            Assert.Equal(UniverseRole.Viewer, result.Role);
            Assert.Equal(AccessSource.GlobalGrant, result.Source);
        }
    }

    [Fact]
    public void The_owner_is_always_Owner_even_with_a_blocking_grant_W_03_4_1()
    {
        var result = Effective(Owner, [ToUser(Owner, UniverseRole.None)]);
        Assert.Equal(UniverseRole.Owner, result.Role);
        Assert.Equal(AccessSource.Owner, result.Source);
    }

    [Fact]
    public void A_user_grant_wins_even_when_lower_than_the_groups_W_03_4_2()
    {
        // The spec's example: shared with Family as Editor, "Kid2: Viewer" downgrades just that person.
        var result = Effective(Kid, [ToGroup(Family, UniverseRole.Editor), ToUser(Kid, UniverseRole.Viewer)], Family);
        Assert.Equal(UniverseRole.Viewer, result.Role);
        Assert.Equal(AccessSource.UserGrant, result.Source);
    }

    [Fact]
    public void A_user_grant_of_None_blocks_all_access_W_03_4_2()
    {
        var result = Effective(Kid, [ToGroup(Family, UniverseRole.Manager), ToEveryone(UniverseRole.Editor), ToUser(Kid, UniverseRole.None)], Family);
        Assert.Equal(UniverseRole.None, result.Role);
        Assert.False(result.CanRead);
    }

    [Fact]
    public void Without_a_user_grant_the_highest_of_groups_and_Everyone_applies_W_03_4_3()
    {
        var grants = new[] { ToGroup(Family, UniverseRole.Viewer), ToGroup(Club, UniverseRole.Manager), ToEveryone(UniverseRole.Editor) };
        Assert.Equal(UniverseRole.Manager, Effective(Kid, grants, Family, Club).Role);
        Assert.Equal(UniverseRole.Editor, Effective(Kid, grants, Family).Role);
        Assert.Equal(UniverseRole.Editor, Effective(Kid, grants).Role);
    }

    [Fact]
    public void A_group_grant_does_not_reach_someone_outside_the_group_W_03_4_4()
    {
        Assert.Equal(UniverseRole.None, Effective(Kid, [ToGroup(Family, UniverseRole.Editor)], Club).Role);
        Assert.Equal(AccessSource.NoAccess, Effective(Kid, []).Source);
    }

    [Fact]
    public void A_group_grant_of_None_gives_nothing_but_does_not_block_W_03_3()
    {
        // None is meaningful only for user grants (A.2), so it is ignored on a group.
        var result = Effective(Kid, [new GrantEntry(GrantAudienceType.Group, Family, UniverseRole.None), ToEveryone(UniverseRole.Viewer)], Family);
        Assert.Equal(UniverseRole.Viewer, result.Role);
        Assert.Equal(AccessSource.EveryoneGrant, result.Source);
    }

    [Fact]
    public void On_a_tie_the_groups_are_named_not_Everyone_whatever_the_order()
    {
        var one = Effective(Kid, [ToEveryone(UniverseRole.Editor), ToGroup(Family, UniverseRole.Editor)], Family);
        var other = Effective(Kid, [ToGroup(Family, UniverseRole.Editor), ToEveryone(UniverseRole.Editor)], Family);
        Assert.Equal(AccessSource.GroupGrant, one.Source);
        Assert.Equal(AccessSource.GroupGrant, other.Source);
        Assert.Equal([Family], one.GroupIds);
    }

    [Fact]
    public void A_grant_is_valid_only_in_the_shapes_of_A_2()
    {
        var id = Guid.CreateVersion7();
        Assert.True(new GrantEntry(GrantAudienceType.User, id, UniverseRole.Viewer).IsValid);
        Assert.True(new GrantEntry(GrantAudienceType.User, id, UniverseRole.None).IsValid);
        Assert.True(new GrantEntry(GrantAudienceType.Group, id, UniverseRole.Manager).IsValid);
        Assert.True(new GrantEntry(GrantAudienceType.Everyone, null, UniverseRole.Editor).IsValid);

        Assert.False(new GrantEntry(GrantAudienceType.User, null, UniverseRole.Viewer).IsValid);
        Assert.False(new GrantEntry(GrantAudienceType.Group, null, UniverseRole.Viewer).IsValid);
        Assert.False(new GrantEntry(GrantAudienceType.Group, id, UniverseRole.None).IsValid);
        Assert.False(new GrantEntry(GrantAudienceType.Everyone, null, UniverseRole.None).IsValid);
        Assert.False(new GrantEntry(GrantAudienceType.Everyone, id, UniverseRole.Viewer).IsValid);
        Assert.False(new GrantEntry(GrantAudienceType.User, id, UniverseRole.Owner).IsValid);
    }
}
