namespace ReunionLiterary.Core.Statistics;

/// <summary>Whether a chart shows what there was on each day, or what changed on it.</summary>
public enum DailyChartMode
{
    /// <summary>The running total after each day (a step line).</summary>
    Total = 0,

    /// <summary>Words added on each day: the change from the day before, net of anything removed. Only words have it.</summary>
    PerDay = 1,
}

/// <summary>One point of a chart series: a local day (a date, no time) and its value.</summary>
public sealed record DailyChartPoint(DateTime Day, double Value);

/// <summary>One line or set of columns: a column of the table, with its points and the number the legend and the default choice use.</summary>
public sealed record DailyChartSeries(
    int Column, string Name, Guid? TypeId, DailyColumnKind Kind, IReadOnlyList<DailyChartPoint> Points, double Weight);

/// <summary>
/// Turns a <see cref="DailyTable"/> into what a chart draws (F-18.2, F-81): the series of one kind (words and node counts have different
/// scales, so they are charted apart), as totals or as change per day. All the choices are made here, in C#; the page only draws them.
/// </summary>
public static class DailyChart
{
    /// <summary>Past this many days a chart groups them by week, which keeps a years-long history fast to draw and readable.</summary>
    public const int MaxDays = 400;

    /// <summary>The series of <paramref name="kind"/> in <paramref name="table"/>; none if the table has no rows or no such column.</summary>
    public static IReadOnlyList<DailyChartSeries> Build(DailyTable table, DailyColumnKind kind, DailyChartMode mode, int maxDays = MaxDays)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDays, 2);
        var perDay = mode == DailyChartMode.PerDay && kind == DailyColumnKind.Words;
        var weekly = table.Rows.Count > maxDays;
        var series = new List<DailyChartSeries>();
        for (var column = 0; column < table.Columns.Count; column++)
        {
            if (table.KindOf(column) != kind)
            {
                continue;
            }

            var days = table.Rows.Select(r => (Day: r.Day.ToDateTime(TimeOnly.MinValue), Value: (double)r.Values[column])).ToList();
            if (perDay)
            {
                var before = 0.0;
                days = [.. days.Select(d =>
                {
                    var change = d.Value - before;
                    before = d.Value;
                    return (d.Day, change);
                })];
            }

            if (weekly)
            {
                days = ByWeek(days, perDay);
            }

            var points = perDay ? days : Stepped(days, weekly ? 7 : 1);
            series.Add(new DailyChartSeries(
                column, table.Columns[column], table.TypeOf(column), kind,
                [.. points.Select(p => new DailyChartPoint(p.Day, p.Value))],
                perDay ? days.Sum(d => d.Value) : days.Count == 0 ? 0 : days[^1].Value));
        }

        return series;
    }

    /// <summary>
    /// The series to show at first (a book with forty chapters shouldn't open as forty lines): the <paramref name="count"/> with the
    /// greatest weight (the latest total, or the most words added), in table order.
    /// </summary>
    public static IReadOnlySet<int> DefaultColumns(IReadOnlyList<DailyChartSeries> series, int count = 8)
    {
        ArgumentNullException.ThrowIfNull(series);
        return series.OrderByDescending(s => s.Weight).ThenBy(s => s.Column).Take(count).Select(s => s.Column).ToHashSet();
    }

    /// <summary>
    /// A total holds between days with edits, so a line must stay flat until the next one and then step (a week apart, in weekly groups, since adjacent weeks aren't a gap). Without a point just before each
    /// change, a line would slope across a quiet month as if the total grew gradually.
    /// </summary>
    private static List<(DateTime Day, double Value)> Stepped(List<(DateTime Day, double Value)> days, int stepDays)
    {
        var result = new List<(DateTime, double)>(days.Count * 2);
        for (var i = 0; i < days.Count; i++)
        {
            if (i > 0 && days[i].Day - days[i - 1].Day > TimeSpan.FromDays(stepDays))
            {
                result.Add((days[i].Day.AddDays(-stepDays), days[i - 1].Value));
            }

            result.Add(days[i]);
        }

        return result;
    }

    /// <summary>Groups days into weeks starting on Monday and dated by that Monday: a total keeps the week's last value, a change adds up.</summary>
    private static List<(DateTime Day, double Value)> ByWeek(List<(DateTime Day, double Value)> days, bool sum) =>
        [.. days
            .GroupBy(d => d.Day.AddDays(-(((int)d.Day.DayOfWeek + 6) % 7)))
            .Select(g => (g.Key, sum ? g.Sum(d => d.Value) : g.Last().Value))];
}
