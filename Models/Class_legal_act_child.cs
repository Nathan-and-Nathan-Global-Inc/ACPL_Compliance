
using System;
using System.ComponentModel.DataAnnotations;
using NPoco;

[TableName("legal_act_child")]
[PrimaryKey("legal_act_chd_slno", AutoIncrement = true)]
/// <summary>
/// Properties defined for legal_act_child
/// </summary>
public class Class_legal_act_child : IDisposable
{
    [Display(Name = "Legal Act Child Slno")]
    public int legal_act_chd_slno { get; set; }

    [Required(ErrorMessage = "Legal Act is required.")]
    [Display(Name = "Legal Act Slno")]
    public int legal_act_slno { get; set; }

    [Required(ErrorMessage = "Legal Act Header is required.")]
    [Display(Name = "Legal Act Header Slno")]
    public int legal_act_hdr_slno { get; set; }

    [Required(ErrorMessage = "Group is required.")]
    [Display(Name = "Group Slno")]
    public int group_slno { get; set; }

    [Required(ErrorMessage = "Group Description is required.")]
    [Display(Name = "Group Description")]
    public string group_desc { get; set; }

    [Required(ErrorMessage = "Activity Description is required.")]
    [Display(Name = "Activity Description")]
    public string activity_description { get; set; }

    [Required(ErrorMessage = "Act / Law / Rules Name is required.")]
    [Display(Name = "Act / Law / Rules Name")]
    public string act_law_rules_name { get; set; }

    [Required(ErrorMessage = "Amendment Version Date Year is required.")]
    [Display(Name = "Amendment / Version Date / Year")]
    public string amendment_version_date_year { get; set; }

    [Required(ErrorMessage = "Rule / Section Applicable is required.")]
    [Display(Name = "Rule / Section Applicable")]
    public string rule_section_applicable { get; set; }

    [Required(ErrorMessage = "Regulatory Body is required.")]
    [Display(Name = "Regulatory Body")]
    public string regulatory_body { get; set; }

    [Display(Name = "Form Nos")]
    public string form_no { get; set; }

    [Display(Name = "Frequency of Renewal")]
    public string freq_renewal { get; set; }

    [Display(Name = "Frequency of Returns")]
    public string freq_returns { get; set; }

    [Display(Name = "Frequency of Entry / Submission")]
    public string freq_entry_submission { get; set; }

    [Display(Name = "Frequency")]
    public int? freq { get; set; }

    [Display(Name = "Date of Filing")]
    public string date_of_filing { get; set; }

    [Display(Name = "Valid From")]
    public string valid_from { get; set; }

    [Display(Name = "Valid Upto")]
    public string valid_upto { get; set; }

    [Display(Name = "Next Due Date")]
    public string next_due_date { get; set; }

    [Display(Name = "Responsibility")]
    public string responsibility { get; set; }

    [Display(Name = "Responsible Person")]
    public string responsible_person { get; set; }

    [Display(Name = "Responsible Person Slno")]
    public int? resp_Slno { get; set; }

    // Financial Year Monthly Columns

    [Display(Name = "April")]
    public string Apr { get; set; }

    [Display(Name = "May")]
    public string May { get; set; }

    [Display(Name = "June")]
    public string Jun { get; set; }

    [Display(Name = "July")]
    public string Jul { get; set; }

    [Display(Name = "August")]
    public string Aug { get; set; }

    [Display(Name = "September")]
    public string Sep { get; set; }

    [Display(Name = "October")]
    public string Oct { get; set; }

    [Display(Name = "November")]
    public string Nov { get; set; }

    [Display(Name = "December")]
    public string Dec { get; set; }

    [Display(Name = "January")]
    public string Jan { get; set; }

    [Display(Name = "February")]
    public string Feb { get; set; }

    [Display(Name = "March")]
    public string Mar { get; set; }

    [Display(Name = "Status")]
    public string status { get; set; }

    [Display(Name = "Remarks")]
    public string remarks { get; set; }

    public string submit_status { get; set; } = "N";

    public string submitted_by { get; set; }

    public string submitted_dt { get; set; }

    public string fin_year { get; set; }

    [Display(Name = "Month")]
    public string month { get; set; }
    public int? dept_slno { get; set; }

    #region IDisposable Support

    private bool disposedValue;

    protected virtual void Dispose(bool disposing)
    {
        if (!disposedValue)
        {
            if (disposing)
            {
                // Dispose managed resources here if required.
            }

            disposedValue = true;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    #endregion
}
