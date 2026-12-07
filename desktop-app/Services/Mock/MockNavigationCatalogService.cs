using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockNavigationCatalogService : INavigationCatalogService
{
    private static readonly IReadOnlyList<NavigationItem> Items =
    [
        new()
        {
            Section = NavigationSection.Dashboard,
            Title = "Dashboard",
            Subtitle = "Operational summary, circulation metrics and daily activity",
            IconKey = "IconDashboard",
            Group = "General"
        },
        new()
        {
            Section = NavigationSection.Catalog,
            Title = "Catalog",
            Subtitle = "Bibliographic works, authors, ISBNs and categories",
            IconKey = "IconCatalog",
            Group = "Collection"
        },
        new()
        {
            Section = NavigationSection.Copies,
            Title = "Copies",
            Subtitle = "Physical inventory, locations and condition status",
            IconKey = "IconCopies",
            Group = "Collection"
        },
        new()
        {
            Section = NavigationSection.Members,
            Title = "Members",
            Subtitle = "Member directory, account status and staff roles",
            IconKey = "IconMembers",
            Group = "Community"
        },
        new()
        {
            Section = NavigationSection.Loans,
            Title = "Loans",
            Subtitle = "Issue loans and process returns",
            IconKey = "IconLoans",
            Group = "Circulation",
            BadgeText = "23"
        },
        new()
        {
            Section = NavigationSection.Reservations,
            Title = "Reservations",
            Subtitle = "FIFO queue, copies ready for pickup and cancellations",
            IconKey = "IconReservations",
            Group = "Circulation",
            BadgeText = "41"
        },
        new()
        {
            Section = NavigationSection.Sanctions,
            Title = "Sanctions",
            Subtitle = "Late-return penalties and account reinstatement history",
            IconKey = "IconSanctions",
            Group = "Circulation"
        },
        new()
        {
            Section = NavigationSection.Reports,
            Title = "Reports",
            Subtitle = "Reading statistics, overdue accounts and collection turnover",
            IconKey = "IconReports",
            Group = "Analytics"
        },
        new()
        {
            Section = NavigationSection.Settings,
            Title = "Settings",
            Subtitle = "Local workstation preferences and environment parameters",
            IconKey = "IconSettings",
            Group = "System"
        }
    ];

    public IReadOnlyList<NavigationItem> GetNavigationItems() => Items;

    public ProvisionalModuleInfo GetModuleOverview(NavigationSection section)
    {
        return section switch
        {
            NavigationSection.Catalog => new ProvisionalModuleInfo
            {
                Section = section,
                Title = "Catalog Management",
                Subtitle = "Bibliographic works, category classification and ISBNs",
                Description = "A provisional module for administering the complete BiblioFlow catalog: title creation and editing, category assignment, unique ISBN validation and cover links.",
                IconKey = "IconCatalog",
                PhaseBadge = "Provisional view - Phase 2",
                PrimaryActionHint = "This will provide a title creation form and category browser.",
                QuickStats =
                [
                    new() { Label = "Registered works", Value = "1,428" },
                    new() { Label = "Active categories", Value = "18" },
                    new() { Label = "Languages", Value = "4" }
                ],
                PlannedCapabilities =
                [
                    "Create, edit and remove bibliographic works",
                    "Instant search by title, author or ISBN",
                    "Manage thematic categories and editorial metadata",
                    "Preview aggregate availability by work"
                ]
            },
            NavigationSection.Loans => new ProvisionalModuleInfo
            {
                Section = section,
                Title = "Circulation: Loans and Returns",
                Subtitle = "Daily counter operations, renewals and due-date control",
                Description = "A provisional module for issuing 14-day loans for available copies, processing returns with automatic delay calculation and managing renewals.",
                IconKey = "IconLoans",
                PhaseBadge = "Provisional view - Phase 3",
                PrimaryActionHint = "This will include fast inventory-code scanning and one-click returns.",
                QuickStats =
                [
                    new() { Label = "Active loans", Value = "486" },
                    new() { Label = "Overdue", Value = "23" },
                    new() { Label = "Due today", Value = "15" }
                ],
                PlannedCapabilities =
                [
                    "Issue loans after checking account and reservation priority",
                    "Process idempotent returns with automatic sanctions for overdue items",
                    "Assign returned copies to the next pending reservation",
                    "Control renewals to a maximum of two extensions when no reservation exists"
                ]
            },
            NavigationSection.Reservations => new ProvisionalModuleInfo
            {
                Section = section,
                Title = "Reservation Management",
                Subtitle = "FIFO title queues and 72-hour counter pickup",
                Description = "A provisional module for monitoring pending reservations, ready pickup copies and completed deliveries converted into active loans.",
                IconKey = "IconReservations",
                PhaseBadge = "Provisional view - Phase 3",
                PrimaryActionHint = "This will confirm counter pickups and cancellations.",
                QuickStats =
                [
                    new() { Label = "Pending queue", Value = "29" },
                    new() { Label = "Ready for pickup", Value = "12" },
                    new() { Label = "Expiring today", Value = "6" }
                ],
                PlannedCapabilities =
                [
                    "View the FIFO queue ordered by work",
                    "Deliver ready reservations and generate automatic loans",
                    "Cancel reservations while releasing and reassigning copies",
                    "Alert staff about pickup deadlines nearing expiration"
                ]
            },
            NavigationSection.Sanctions => new ProvisionalModuleInfo
            {
                Section = section,
                Title = "Sanctions and Penalties",
                Subtitle = "Tracking suspensions caused by late returns",
                Description = "A provisional module for auditing active and historical sanctions derived from overdue returns and supervising automatic member reinstatement.",
                IconKey = "IconSanctions",
                PhaseBadge = "Provisional view - Phase 4",
                PrimaryActionHint = "This will allow staff to review suspension periods and source loans.",
                QuickStats =
                [
                    new() { Label = "Active sanctions", Value = "11" },
                    new() { Label = "Expire this week", Value = "4" },
                    new() { Label = "Monthly history", Value = "38" }
                ],
                PlannedCapabilities =
                [
                    "Filter active, expired and cancelled sanctions",
                    "Trace sanctions to the originating loan and member",
                    "Verify end dates and automatic reinstatement",
                    "Support justified administrative reversal in the future"
                ]
            },
            NavigationSection.Reports => new ProvisionalModuleInfo
            {
                Section = section,
                Title = "Reports and Statistics",
                Subtitle = "Usage indicators, in-demand works and overdue items",
                Description = "A provisional module for analyzing library performance over date ranges, detecting reservation bottlenecks and exporting operational reports.",
                IconKey = "IconReports",
                PhaseBadge = "Provisional view - Phase 5",
                PrimaryActionHint = "This will include monthly comparison charts and CSV/Excel export.",
                QuickStats =
                [
                    new() { Label = "Loans - 30 days", Value = "612" },
                    new() { Label = "On-time rate", Value = "95.3%" },
                    new() { Label = "Average turnover", Value = "2.4x" }
                ],
                PlannedCapabilities =
                [
                    "Rank works and categories by loans over a selected period",
                    "Show monthly loan and return trends",
                    "Report overdue items and inactive copies",
                    "Export tables to a tabular format"
                ]
            },
            NavigationSection.Settings => new ProvisionalModuleInfo
            {
                Section = section,
                Title = "Workstation Settings",
                Subtitle = "Interface, counter and data environment settings",
                Description = "A provisional module for configuring local librarian preferences, barcode scanner behavior and application environment diagnostics.",
                IconKey = "IconSettings",
                PhaseBadge = "Provisional view - System",
                PrimaryActionHint = "The Supabase connection will be integrated safely in later phases.",
                QuickStats =
                [
                    new() { Label = "Data source", Value = "Local mock" },
                    new() { Label = "Client version", Value = "0.1.0" },
                    new() { Label = "Runtime", Value = ".NET 10 WPF" }
                ],
                PlannedCapabilities =
                [
                    "Select a default branch and counter",
                    "Configure table density and visual alerts",
                    "Configure a barcode scanner as keyboard input",
                    "View version and connectivity status"
                ]
            },
            _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
        };
    }
}
