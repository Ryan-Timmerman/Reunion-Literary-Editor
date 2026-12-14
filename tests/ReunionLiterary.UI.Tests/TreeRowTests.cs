using Bunit;
using ReunionLiterary.UI.Components;

namespace ReunionLiterary.UI.Tests;

/// <summary>A tree row scrolls itself into view when it becomes the selected one (a breadcrumb or link may select a row that is out of sight).</summary>
public sealed class TreeRowTests : BunitContext
{
    public TreeRowTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    [Fact]
    public void A_row_that_becomes_selected_takes_the_focus_once_so_it_scrolls_into_view()
    {
        var row = Render<TreeRow>(p => p.Add(c => c.Selected, false));
        Assert.Empty(JSInterop.Invocations);

        row.Render(p => p.Add(c => c.Selected, true));
        row.WaitForAssertion(() => JSInterop.VerifyFocusAsyncInvoke());
        var focuses = JSInterop.Invocations.Count;

        row.Render(p => p.Add(c => c.Selected, true).Add(c => c.Class, "other")); // rendering again leaves the list alone
        Assert.Equal(focuses, JSInterop.Invocations.Count);
    }

    [Fact]
    public void A_row_that_is_selected_when_it_first_shows_takes_the_focus()
    {
        Render<TreeRow>(p => p.Add(c => c.Selected, true));

        JSInterop.VerifyFocusAsyncInvoke();
    }

    [Fact]
    public void A_row_that_is_not_selected_never_takes_the_focus()
    {
        Render<TreeRow>(p => p.Add(c => c.Selected, false).Add(c => c.Class, "x"));

        Assert.Empty(JSInterop.Invocations);
    }
}
