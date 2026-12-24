namespace ServiceDefaults.Security;

/// <summary>
/// Who may do what with an organization's records: its cases, documents, workflows, dashboard and internal notices.
/// Staff work on them, a compliance officer sees all of them and changes none, and a client sees only their own.
/// Every other role sees none. The policies in <see cref="Policies"/> and the services' queries both read this.
/// </summary>
public static class RecordAccess
{
    /// <summary>Roles that create and change records.</summary>
    public static readonly IReadOnlyList<string> Staff =
        [Roles.SystemAdmin, Roles.OrganizationAdmin, Roles.Attorney, Roles.Paralegal];

    /// <summary>Roles that see every record of their organization.</summary>
    public static readonly IReadOnlyList<string> Reviewers = [.. Staff, Roles.ComplianceOfficer];

    /// <summary>True when the caller may create and change the organization's records.</summary>
    public static bool MayChangeRecords(this UserContext user) => Staff.Any(user.IsInRole);

    /// <summary>True when the caller may see all of the organization's records, not only their own.</summary>
    public static bool SeesAllRecords(this UserContext user) => Reviewers.Any(user.IsInRole);
}
