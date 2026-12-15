using ReunionLiterary.Core.Statistics;

namespace ReunionLiterary.Core.Tests.Statistics;

/// <summary>What the daily counts chart draws (F-18.2, F-81): scales kept apart, steps between edits, change per day, weekly grouping.</summary>
public sealed class DailyChartTests
{
    private static readonly Guid s_people = Guid.CreateVersion7();

    private static DailyRow Row(DateOnly day, params int[] values) => new(day, day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), values);

    private static DailyTable Table(params DailyRow[] rows) => new(["Story words", "Documents", "People"], rows)
    {
        Kinds = [DailyColumnKind.Words, DailyColumnKind.Count, DailyColumnKind.Count],
        TypeIds = [null, null, s_people],
    };

    [Fact]
    public void Words_and_counts_are_charted_apart_and_a_series_knows_its_type()
    {
        var table = Table(Row(new(2026, 12, 1), 100, 2, 1));

        var words = DailyChart.Build(table, DailyColumnKind.Words, DailyChartMode.Total);
        var counts = DailyChart.Build(table, DailyColumnKind.Count, DailyChartMode.Total);

        Assert.Equal(["Story words"], words.Select(s => s.Name));
        Assert.Equal(["Documents", "People"], counts.Select(s => s.Name));
        Assert.Equal(s_people, counts[1].TypeId);
    }

    [Fact]
    public void A_total_holds_flat_until_the_day_before_the_next_change()
    {
        var table = Table(Row(new(2026, 12, 1), 100, 0, 0), Row(new(2026, 12, 10), 150, 0, 0), Row(new(2026, 12, 11), 160, 0, 0));

        var points = DailyChart.Build(table, DailyColumnKind.Words, DailyChartMode.Total).Single().Points;

        Assert.Equal(
            [(1, 100), (9, 100), (10, 150), (11, 160)],
            points.Select(p => (p.Day.Day, (int)p.Value)));
    }

    [Fact]
    public void Per_day_shows_the_change_from_the_day_before_net_of_removals()
    {
        var table = Table(Row(new(2026, 12, 1), 100, 0, 0), Row(new(2026, 12, 3), 160, 0, 0), Row(new(2026, 12, 4), 150, 0, 0));

        var series = DailyChart.Build(table, DailyColumnKind.Words, DailyChartMode.PerDay).Single();

        Assert.Equal([100, 60, -10], series.Points.Select(p => (int)p.Value));
        Assert.Equal(150, series.Weight);
    }

    [Fact]
    public void Counts_have_no_per_day_view_and_stay_totals()
    {
        var table = Table(Row(new(2026, 12, 1), 0, 2, 0), Row(new(2026, 12, 2), 0, 5, 0));

        var documents = DailyChart.Build(table, DailyColumnKind.Count, DailyChartMode.PerDay)[0];

        Assert.Equal([2, 5], documents.Points.Select(p => (int)p.Value));
    }

    [Fact]
    public void A_long_history_is_grouped_by_week_dated_by_monday()
    {
        var rows = Enumerable.Range(0, 20).Select(i => Row(new DateOnly(2026, 11, 2).AddDays(i), (i + 1) * 10, 0, 0)).ToArray(); // Mon 2 Nov .. Sun 22 Nov
        var table = Table(rows);

        var total = DailyChart.Build(table, DailyColumnKind.Words, DailyChartMode.Total, maxDays: 5).Single().Points;
        var change = DailyChart.Build(table, DailyColumnKind.Words, DailyChartMode.PerDay, maxDays: 5).Single().Points;

        Assert.Equal([new DateTime(2026, 11, 2), new DateTime(2026, 11, 9), new DateTime(2026, 11, 16)], total.Select(p => p.Day));
        Assert.Equal([70, 140, 200], total.Select(p => (int)p.Value)); // the last value of each week (a week has seven days; the last has six)
        Assert.Equal(200, change.Sum(p => p.Value)); // the changes add up to the final total
    }

    [Fact]
    public void The_first_chart_shows_the_heaviest_series_in_table_order()
    {
        var table = new DailyTable(["A", "B", "C", "D"], [Row(new(2026, 12, 1), 5, 50, 20, 1)]);
        var series = DailyChart.Build(table, DailyColumnKind.Words, DailyChartMode.Total);

        Assert.Equal([1, 2], DailyChart.DefaultColumns(series, 2).Order());
    }

    [Fact]
    public void A_table_with_no_rows_has_series_with_no_points()
    {
        var series = DailyChart.Build(Table(), DailyColumnKind.Words, DailyChartMode.Total);

        Assert.Empty(Assert.Single(series).Points);
    }
}
