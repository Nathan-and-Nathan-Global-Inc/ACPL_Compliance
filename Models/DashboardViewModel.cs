using System;
using System.Collections.Generic;

/// <summary>
/// View model for the Compliance module dashboard.
/// </summary>
public class DashboardViewModel
{
    public DateTime GeneratedAt { get; set; } = DateTime.Now;
    public string SelectedFinYear { get; set; } = string.Empty;
    public List<string> AvailableFinYears { get; set; } = new List<string>();

    // Certificate compliance
    public int CertTotal { get; set; }
    public int CertOverdue { get; set; }
    public int CertDueSoon { get; set; }   // within 30 days
    public int CertHealthy { get; set; }

    // Factory acts (FY-wise entries; each FY has many requirement rows)
    public int FactoryMasterCount { get; set; }
    public int FactoryEntryTotal { get; set; }
    public int FactoryEntrySubmitted { get; set; }
    public int FactoryEntryPending { get; set; }
    public int FactoryRecordCount { get; set; }
    public int FactoryOverdue { get; set; }
    public int FactoryDueSoon { get; set; }

    // Legal acts (FY-wise, month-wise submission; records belong to a month entry)
    public int LegalMasterCount { get; set; }
    public int LegalMonthTotal { get; set; }
    public int LegalMonthSubmitted { get; set; }
    public int LegalMonthPending { get; set; }
    public int LegalRecordCount { get; set; }
    public int LegalOverdue { get; set; }
    public int LegalDueSoon { get; set; }

    // Masters
    public int GroupCount { get; set; }

    public List<DashboardChartRow> CertStatusData { get; set; } = new List<DashboardChartRow>();
    public List<DashboardChartRow> FactoryStatusData { get; set; } = new List<DashboardChartRow>();
    public List<DashboardChartRow> LegalStatusData { get; set; } = new List<DashboardChartRow>();
    public List<DashboardChartRow> ModuleMixData { get; set; } = new List<DashboardChartRow>();
    public List<DashboardLegalMonthRow> LegalMonthWiseData { get; set; } = new List<DashboardLegalMonthRow>();

    public List<DashboardDueItem> DueSoonItems { get; set; } = new List<DashboardDueItem>();
    public List<DashboardDueItem> OverdueItems { get; set; } = new List<DashboardDueItem>();
}

/// <summary>
/// Generic label/value/color row used for chart data.
/// </summary>
public class DashboardChartRow
{
    public string label { get; set; } = string.Empty;
    public decimal val { get; set; }
    public string color { get; set; } = "#006536";
}

public class DashboardLegalMonthRow
{
    public string month { get; set; } = string.Empty;      // YYYY-MM
    public string label { get; set; } = string.Empty;      // Apr 2026
    public int recordCount { get; set; }
    public int submitted { get; set; }   // 0/1 for chart
    public int pending { get; set; }     // 0/1 for chart
    public string status { get; set; } = "Not entered"; // Submitted / Pending / Not entered
    public string url { get; set; } = string.Empty;
}

/// <summary>
/// A single upcoming/overdue item shown in attention lists.
/// </summary>
public class DashboardDueItem
{
    public string Module { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
    public string DueDate { get; set; } = string.Empty;
    public int DaysLeft { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Link { get; set; } = string.Empty;
}

/// <summary>
/// Row returned by scalar count / aggregate queries.
/// </summary>
public class DashboardCountRow
{
    public decimal cnt { get; set; }
}
