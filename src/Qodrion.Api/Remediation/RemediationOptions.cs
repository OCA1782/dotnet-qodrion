namespace Qodrion.Api.Remediation;

/// <summary>`ReportsOptions` deseniyle tutarlı — diff dosyaları için yerel depolama kökü.</summary>
public class RemediationOptions
{
    public const string SectionName = "Remediation";

    public string StorageRoot { get; set; } = "./data/remediation";
}
