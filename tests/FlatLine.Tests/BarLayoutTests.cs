using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProgresLista;

namespace FlatLine.Tests;

[TestClass]
public sealed class BarLayoutTests
{
    private static SessionNode S(string id, string state, long updated = 1000, string? parent = null) =>
        new(id, state, updated, parent);

    private static BarLayout Build(IEnumerable<SessionNode> sessions, params string[] pins) =>
        BarLayout.Build(sessions, pins.ToHashSet(), counterResetAt: 0);

    private static string[] Ids(IEnumerable<SessionGroup> groups) => groups.Select(g => g.Root.Id).ToArray();

    [TestMethod]
    public void Standalone_sessions_go_to_pinned_attention_running_or_done()
    {
        var layout = Build(new[]
        {
            S("pin", "running"), S("att", "attention"), S("run", "running"), S("done", "done"),
        }, "pin");

        CollectionAssert.AreEqual(new[] { "pin" }, Ids(layout.Pinned));
        CollectionAssert.AreEqual(new[] { "att" }, layout.Attention.Select(s => s.Id).ToArray());
        CollectionAssert.AreEqual(new[] { "run" }, Ids(layout.Running));
        CollectionAssert.AreEqual(new[] { "done" }, Ids(layout.Done));
    }

    [TestMethod]
    public void Subsessions_are_listed_under_their_umbrella_not_on_their_own()
    {
        var layout = Build(new[]
        {
            S("umb", "running"), S("a", "running", parent: "umb"), S("b", "running", parent: "umb"),
        });

        var umbrella = layout.Running.Single();
        Assert.AreEqual("umb", umbrella.Root.Id);
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, umbrella.Children.Select(c => c.Root.Id).ToArray());
        Assert.IsTrue(umbrella.IsUmbrella);
    }

    [TestMethod]
    public void Umbrella_is_done_only_when_all_its_subsessions_are_idle()
    {
        var busy = Build(new[] { S("umb", "done"), S("a", "done", parent: "umb"), S("b", "running", parent: "umb") });
        Assert.AreEqual(SessionState.Running, busy.Running.Single().State);
        Assert.AreEqual(0, busy.Done.Count);

        var idle = Build(new[] { S("umb", "done"), S("a", "done", parent: "umb"), S("b", "done", parent: "umb") });
        Assert.AreEqual(SessionState.Done, idle.Done.Single().State);
        Assert.AreEqual(0, idle.Running.Count);
    }

    [TestMethod]
    public void Subsession_needing_attention_shows_on_the_bar_and_its_umbrella_stays_gray()
    {
        var layout = Build(new[] { S("umb", "done"), S("a", "attention", parent: "umb") });

        CollectionAssert.AreEqual(new[] { "a" }, layout.Attention.Select(s => s.Id).ToArray());
        Assert.AreEqual(SessionState.Running, layout.Running.Single().State);
    }

    [TestMethod]
    public void Umbrella_on_the_bar_keeps_its_subsessions_reachable_from_its_tab()
    {
        var attention = Build(new[] { S("umb", "attention"), S("a", "running", parent: "umb") });
        CollectionAssert.AreEqual(new[] { "umb" }, attention.Attention.Select(s => s.Id).ToArray());
        CollectionAssert.AreEqual(new[] { "a" }, attention.Running.Single().Children.Select(c => c.Root.Id).ToArray());

        var pinned = Build(new[] { S("umb", "done"), S("a", "done", parent: "umb") }, "umb");
        CollectionAssert.AreEqual(new[] { "umb" }, Ids(pinned.Pinned));
        CollectionAssert.AreEqual(new[] { "a" }, pinned.Done.Single().Children.Select(c => c.Root.Id).ToArray());
    }

    [TestMethod]
    public void Nested_subsessions_belong_to_the_topmost_umbrella_on_the_bar()
    {
        var layout = Build(new[]
        {
            S("orphan", "running", parent: "not-on-bar"),
            S("umb", "running"), S("a", "running", parent: "umb"), S("a1", "running", parent: "a"),
        });

        CollectionAssert.AreEquivalent(new[] { "orphan", "umb" }, Ids(layout.Running));
        var umbrella = layout.Running.Single(g => g.Root.Id == "umb");
        CollectionAssert.AreEqual(new[] { "a" }, umbrella.Children.Select(c => c.Root.Id).ToArray());
        CollectionAssert.AreEqual(new[] { "a1" }, umbrella.Children.Single().Children.Select(c => c.Root.Id).ToArray());
    }

    [TestMethod]
    public void Umbrellas_nest_to_any_depth_and_each_level_sums_up_its_own_subtree()
    {
        // umb → mid → sub → leaf; jen leaf ještě běží.
        var layout = Build(new[]
        {
            S("umb", "done", 100), S("mid", "done", 200, parent: "umb"), S("sub", "done", 300, parent: "mid"),
            S("leaf", "running", 400, parent: "sub"), S("side", "done", 250, parent: "umb"),
        });

        var umb = layout.Running.Single();
        Assert.AreEqual("umb", umb.Root.Id);
        CollectionAssert.AreEqual(new[] { "mid", "side" }, umb.Children.Select(c => c.Root.Id).ToArray());
        var mid = umb.Children[0];
        var sub = mid.Children.Single();
        Assert.AreEqual("leaf", sub.Children.Single().Root.Id);
        Assert.AreEqual(SessionState.Running, mid.State);
        Assert.AreEqual(SessionState.Running, sub.State);
        Assert.AreEqual(SessionState.Done, umb.Children[1].State);
        Assert.AreEqual(400, umb.Updated);
        Assert.AreEqual(4, umb.Descendants.Count());
    }

    [TestMethod]
    public void Running_counts_active_sessions_at_each_depth()
    {
        // umb → (mid → (x běží, y hotová), z hotová); solo běží; done-umb je celá hotová.
        var layout = Build(new[]
        {
            S("umb", "done"), S("mid", "done", parent: "umb"), S("x", "running", parent: "mid"),
            S("y", "done", parent: "mid"), S("z", "done", parent: "umb"),
            S("solo", "running"), S("done-umb", "done"), S("d1", "done", parent: "done-umb"),
        });

        CollectionAssert.AreEqual(new[] { 2, 1, 1 }, layout.RunningByDepth.ToArray());
    }

    [TestMethod]
    public void Running_counts_are_a_single_zero_when_nothing_runs()
    {
        CollectionAssert.AreEqual(new[] { 0 }, Build(new[] { S("d", "done") }).RunningByDepth.ToArray());
    }

    [TestMethod]
    public void Sessions_spawning_each_other_in_a_cycle_do_not_hang()
    {
        var layout = Build(new[] { S("x", "running", parent: "y"), S("y", "running", parent: "x") });
        Assert.AreEqual(2, layout.Running.Sum(g => 1 + g.Children.Count));
    }

    [TestMethod]
    public void Done_counter_shows_how_many_are_listed_and_how_many_arrived_since_reset()
    {
        var sessions = Enumerable.Range(0, 20).Select(i => S("d" + i, "done", updated: 1000 + i)).ToList();

        var layout = BarLayout.Build(sessions, new HashSet<string>(), counterResetAt: 1018);

        Assert.AreEqual(20, layout.Done.Count);
        Assert.AreEqual(1, layout.DoneNew);   // jen d19 dokončila po vynulování
    }

    [TestMethod]
    public void New_marks_exactly_the_done_groups_counted_by_the_blue_badge()
    {
        var layout = BarLayout.Build(new[] { S("old", "done", 500), S("new", "done", 1500), S("run", "running", 1500) },
            new HashSet<string>(), counterResetAt: 1000);

        CollectionAssert.AreEqual(new[] { "new" }, layout.Done.Where(layout.IsNew).Select(g => g.Root.Id).ToArray());
        Assert.AreEqual(1, layout.DoneNew);
    }

    // --- Staré sessions ---

    private const long Day = BarLayout.StaleAfterMs;

    [TestMethod]
    public void Archived_sessions_are_not_on_the_bar_even_when_pinned()
    {
        var layout = BarLayout.Build(new[]
        {
            new SessionNode("pin", "running", 1000, null, Archived: true),
            new SessionNode("done", "done", 1000, null, Archived: true),
            new SessionNode("att", "attention", 1000, null, Archived: true),
        }, new HashSet<string> { "pin" }, counterResetAt: 0, now: 2000);

        Assert.AreEqual(0, layout.Pinned.Count + layout.Attention.Count + layout.Running.Count + layout.Done.Count);
    }

    [TestMethod]
    public void Sessions_inactive_for_a_day_disappear_except_pinned()
    {
        long now = 10 * Day;
        var layout = BarLayout.Build(new[]
        {
            S("old-done", "done", now - Day), S("old-att", "attention", now - Day), S("old-run", "running", now - Day),
            S("old-pin", "done", now - 5 * Day), S("fresh", "done", now - Day + 1),
        }, new HashSet<string> { "old-pin" }, counterResetAt: 0, now: now);

        CollectionAssert.AreEqual(new[] { "old-pin" }, Ids(layout.Pinned));
        Assert.AreEqual(0, layout.Attention.Count);
        Assert.AreEqual(0, layout.Running.Count);
        CollectionAssert.AreEqual(new[] { "fresh" }, Ids(layout.Done));
    }

    [TestMethod]
    public void Umbrella_stays_while_any_of_its_subsessions_is_active()
    {
        long now = 10 * Day;
        var layout = BarLayout.Build(new[]
        {
            S("umb", "done", now - 3 * Day), S("old", "done", now - 2 * Day, parent: "umb"), S("new", "attention", now - 60_000, parent: "umb"),
        }, new HashSet<string>(), counterResetAt: 0, now: now);

        var umbrella = layout.Running.Single();
        Assert.AreEqual("umb", umbrella.Root.Id);
        Assert.AreEqual(2, umbrella.Children.Count);
        CollectionAssert.AreEqual(new[] { "new" }, layout.Attention.Select(s => s.Id).ToArray());
    }
}
