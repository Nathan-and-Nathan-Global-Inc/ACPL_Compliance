using System;
using System.Collections.Generic;

/// <summary>
/// View model for the Compliance module dashboard.
/// </summary>
public class DashboardViewModel
{
    public DateTime GeneratedAt { get; set; } = DateTime.Now;

    // Certificate compliance
    public int CertTotal { get; set; }
    public int CertOverdue { get; set; }
    public int CertDueSoon { get; set; }   // within 30 days
    public int CertHealthy { get; set; }

    // Factory acts
    public int FactoryMasterCount { get; set; }
    public int FactoryTotal { get; set; }
    public int FactorySubmitted { get; set; }
    public int FactoryPending { get; set; }
    public int FactoryOverdue { get; set; }
    public int FactoryDueSoon { get; set; }

    // Legal acts
    public int LegalMasterCount { get; set; }
    public int LegalTotal { get; set; }
    public int LegalSubmitted { get; set; }
    public int LegalPending { get; set; }
    public int LegalOverdue { get; set; }
    public int LegalDueSoon { get; set; }

    // Masters
    public int GroupCount { get; set; }

    public List<DashboardChartRow> CertStatusData { get; set; } = new List<DashboardChartRow>();
    public List<DashboardChartRow> FactoryStatusData { get; set; } = new List<DashboardChartRow>();
    public List<DashboardChartRow> LegalStatusData { get; set; } = new List<DashboardChartRow>();
    public List<DashboardChartRow> ModuleMixData { get; set; } = new List<DashboardChartRow>();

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
