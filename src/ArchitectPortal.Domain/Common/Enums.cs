namespace ArchitectPortal.Domain.Common;

public enum StaffRole
{
    SystemAdministrator = 1,
    ArchitectDepartment = 2,
    DocumentVerificationOfficer = 3,
    AccountsDepartment = 4,
    DepartmentHead = 5,
    StructuralEngineer = 6,
}

public enum RequestStatus
{
    RequestGenerated = 1,
    AwaitingPayment = 2,
    PaymentVerified = 3,
    AwaitingCustomer = 4,
    UnderReview = 5,
    DrawingInProgress = 6,
    DrawingUploaded = 7,
    Completed = 8,
    Cancelled = 9,
}

public enum DocumentStatus
{
    /// <summary>On the checklist; the department has not yet said whether it holds a copy.</summary>
    Required = 1,
    Uploaded = 2,

    /// <summary>Missing. The customer is asked to upload it.</summary>
    Pending = 3,
    UnderVerification = 4,
    Accepted = 5,
    Rejected = 6,
}

public enum PaymentStatus
{
    Unpaid = 1,
    ChallanGenerated = 2,
    Paid = 3,
    Cancelled = 4,
    Expired = 5,
}

/// <summary>Which area the rate per square foot is applied to.</summary>
public enum ChargeBasis
{
    PlotArea = 1,
    CoveredArea = 2,
}

public enum MessageKind
{
    Message = 1,

    /// <summary>A question from the department that stays open until the customer answers it.</summary>
    InformationRequest = 2,
    AdditionalInformation = 3,
}

public enum SenderType
{
    Staff = 1,
    Customer = 2,
}

public enum FileCategory
{
    Document = 1,
    MessageAttachment = 2,
    Drawing = 3,
    InspectionEvidence = 4,
    InspectionPhoto = 5,
}

/// <summary>Who designs: the department, or an architect the customer has hired.</summary>
public enum DesignProcess
{
    InHouse = 1,
    OutOfHouse = 2,
}

public enum DesignType
{
    New = 1,
    Revision = 2,
    Extension = 3,
}

public enum Urgency
{
    None = 1,
    Urgent = 2,
    Executive = 3,
}

public enum Discipline
{
    Architecture = 1,
    Structure = 2,
    Mep = 3,
}

public enum Gender
{
    Male = 1,
    Female = 2,
    Other = 3,
}

/// <summary>How a customer account came to exist.</summary>
public enum AccountSource
{
    Payment = 1,
    Staff = 2,
    SignUp = 3,
}

public enum SignUpStatus
{
    Waiting = 1,
    Approved = 2,
    Rejected = 3,
}

public enum CustomerFileKind
{
    Photo = 1,
    Cnic = 2,
    Noc = 3,
}

public enum VisitSlot
{
    Morning = 1,
    Afternoon = 2,
}

/// <summary>Values below 3 are open. A database index relies on that.</summary>
public enum InspectionStatus
{
    Requested = 1,
    Scheduled = 2,

    /// <summary>Passed: work may go past this stage.</summary>
    Released = 3,

    /// <summary>Critical finding: the affected work must stop until it is resolved.</summary>
    Hold = 4,
    Reinspection = 5,
    Cancelled = 6,

    /// <summary>The engineer set this stage aside for this plot.</summary>
    NotRequired = 7,
}

public enum CheckResult
{
    NotChecked = 1,
    Acceptable = 2,
    Deviation = 3,
    NotApplicable = 4,
}
