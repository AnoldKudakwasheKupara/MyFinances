// States the website works out and the app shows. They keep the
// namespaces they had in the website, so its code reads as before.

namespace MyFinances.Services
{
    public enum BillState
    {
        Upcoming,
        DueSoon,
        Overdue,
        Inactive
    }

    public enum BudgetState
    {
        OnTrack,
        Warning,
        Over
    }
}

namespace MyFinances.Services.Reporting
{
    public enum SeriesGrain
    {
        Monthly,
        Quarterly,
        Yearly
    }
}
