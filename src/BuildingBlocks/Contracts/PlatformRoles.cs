namespace Contracts;

/// <summary>
/// Canonical role names shared across IdentityService and downstream authorization checks.
/// </summary>
public static class PlatformRoles
{
    public const string SystemAdmin = "SystemAdmin";
    public const string OrganizationAdmin = "OrganizationAdmin";
    public const string ComplianceOfficer = "ComplianceOfficer";
    public const string SecurityAuditor = "SecurityAuditor";
    public const string Admin = "Admin";
    public const string Attorney = "Attorney";
    public const string Paralegal = "Paralegal";
    public const string User = "User";
    public const string Client = "Client";

    public static readonly string[] All =
    [
        SystemAdmin,
        OrganizationAdmin,
        ComplianceOfficer,
        SecurityAuditor,
        Admin,
        Attorney,
        Paralegal,
        User,
        Client
    ];

    public static readonly string[] AuditAllowed =
    [
        SystemAdmin,
        ComplianceOfficer,
        SecurityAuditor,
        OrganizationAdmin
    ];

    public static readonly string[] ReportingAllowed =
    [
        SystemAdmin,
        OrganizationAdmin,
        ComplianceOfficer,
        SecurityAuditor,
        Admin,
        Attorney,
        Paralegal
    ];

    public static readonly string[] AdminRoles =
    [
        SystemAdmin,
        OrganizationAdmin,
        Admin
    ];
}
