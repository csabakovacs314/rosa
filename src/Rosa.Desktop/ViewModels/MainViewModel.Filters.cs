using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Rosa.Desktop.ViewModels;

/// <summary>Date filter: a bar per month, click one month, then another to make a range.</summary>
public sealed partial class MainViewModel
{
    private const double MaxBarHeight = 56;

    public ObservableCollection<MonthBucket> Months { get; } = new();

    /// <summary>First day included.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDateFilter), nameof(DateFilterText), nameof(DateFilterName))]
    private DateTime? _dateFrom;

    /// <summary>First day no longer included.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDateFilter), nameof(DateFilterText), nameof(DateFilterName))]
    private DateTime? _dateTo;

    public bool HasDateFilter => DateFrom != null;

    public bool HasMonths => Months.Count > 0;

    public string DateFilterText
    {
        get
        {
            if (DateFrom is not { } from || DateTo is not { } to)
            {
                return "Any date";
            }

            var last = to.AddMonths(-1);
            var inv = CultureInfo.InvariantCulture;
            return from == last ? from.ToString("MMM yyyy", Rosa.Core.Text.L.UiCulture) : $"{from.ToString("MMM yyyy", Rosa.Core.Text.L.UiCulture)} to {last.ToString("MMM yyyy", Rosa.Core.Text.L.UiCulture)}";
        }
    }

    public string DateFilterName => HasDateFilter ? $"Date filter: {DateFilterText}. Change" : "Date filter: any date. Choose months";

    public string DateHelpText => DateFrom != null && DateTo == DateFrom.Value.AddMonths(1)
        ? "Click another month to make a range, or the same month to go back to any date."
        : "Click a month to show only the photos taken then.";

    private void BuildMonths()
    {
        var groups = _all.Where(p => p.Taken != null)
            .GroupBy(p => (p.Taken!.Value.Year, p.Taken!.Value.Month))
            .ToDictionary(g => g.Key, g => g.Count());
        Months.Clear();
        if (groups.Count == 0)
        {
            OnPropertyChanged(nameof(HasMonths));
            return;
        }

        var first = groups.Keys.Min();
        var last = groups.Keys.Max();
        var max = groups.Values.Max();
        var m = new DateTime(first.Year, first.Month, 1);
        var end = new DateTime(last.Year, last.Month, 1);
        // At most 20 years of months; older outliers (a camera clock never set) still count, they just get no bar
        if ((end.Year - m.Year) * 12 + end.Month - m.Month > 240)
        {
            m = end.AddMonths(-240);
        }

        var isFirst = true;
        for (; m <= end; m = m.AddMonths(1))
        {
            var count = groups.GetValueOrDefault((m.Year, m.Month));
            Months.Add(new MonthBucket(m.Year, m.Month, count, count == 0 ? 2 : Math.Max(4, MaxBarHeight * count / max)) { IsFirst = isFirst, Select = SelectMonthCommand });
            isFirst = false;
        }

        MarkMonths();
        OnPropertyChanged(nameof(HasMonths));
    }

    private void MarkMonths()
    {
        foreach (var b in Months)
        {
            b.IsInRange = DateFrom is { } from && DateTo is { } to && b.Start >= from && b.Start < to;
        }

        OnPropertyChanged(nameof(DateHelpText));
    }

    [RelayCommand]
    private void SelectMonth(MonthBucket month)
    {
        var start = month.Start;
        if (DateFrom is { } from && DateTo is { } to && to == from.AddMonths(1))
        {
            // One month chosen: a second click on it clears, on another month makes a range
            if (start == from)
            {
                ClearDate();
                return;
            }

            DateFrom = start < from ? start : from;
            DateTo = start < from ? to : start.AddMonths(1);
        }
        else
        {
            DateFrom = start;
            DateTo = start.AddMonths(1);
        }

        MarkMonths();
        ApplyFilter();
    }

    [RelayCommand]
    private void ClearDate()
    {
        DateFrom = null;
        DateTo = null;
        MarkMonths();
        ApplyFilter();
    }

    /// <summary>For tests and the day route: show one period.</summary>
    public void SetDateRange(DateTime from, DateTime toExclusive)
    {
        DateFrom = from;
        DateTo = toExclusive;
        MarkMonths();
        ApplyFilter();
    }
}
