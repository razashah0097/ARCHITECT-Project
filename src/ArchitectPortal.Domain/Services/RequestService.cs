using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

public record DesignInfo(
    string? NatureOfConstruction = null, DesignProcess DesignProcess = DesignProcess.InHouse, DesignType DesignType = DesignType.New,
    Urgency Urgency = Urgency.None, string? OptionalFeatures = null, string? ArchitectName = null, string? ArchitectContact = null,
    string? EngineerName = null, string? EngineerFirm = null);

/// <summary>Everything that happens to a request apart from money.</summary>
public class RequestService(
    IPortalDb db, IPlotDirectory plots, FileService files, NotificationService notify,
    PortalClock clock, ICurrentUser user)
{
    /// <summary>Status changes a person can make by hand. The rest follow from payments, uploads and answers.</summary>
    private static readonly Dictionary<RequestStatus, RequestStatus[]> ManualMoves = new()
    {
        [RequestStatus.RequestGenerated] = [RequestStatus.Cancelled],
        [RequestStatus.AwaitingPayment] = [RequestStatus.Cancelled],
        [RequestStatus.PaymentVerified] = [RequestStatus.UnderReview, RequestStatus.DrawingInProgress, RequestStatus.Cancelled],
        [RequestStatus.AwaitingCustomer] = [RequestStatus.UnderReview, RequestStatus.DrawingInProgress, RequestStatus.Cancelled],
        [RequestStatus.UnderReview] = [RequestStatus.DrawingInProgress, RequestStatus.Cancelled],
        [RequestStatus.DrawingInProgress] = [RequestStatus.UnderReview, RequestStatus.Cancelled],
        [RequestStatus.DrawingUploaded] = [RequestStatus.DrawingInProgress, RequestStatus.Completed],
        [RequestStatus.Completed] = [],
        [RequestStatus.Cancelled] = []
    };

    public static IReadOnlyList<RequestStatus> NextStatuses(RequestStatus from) => ManualMoves[from];

    public async Task<ArchRequest> CreateAsync(string plotRef, decimal? coveredArea, string? notes, DesignInfo design, CancellationToken ct = default)
    {
        if (coveredArea is <= 0) throw new DomainRuleException("The covered area must be more than zero.");
        var plot = await plots.FindAsync(plotRef, ct) ?? throw new DomainRuleException("That plot was not found in the plot records.");
        var cnic = PlotIdentity.Cnic(plot.Cnic);
        if (cnic.Length == 0) throw new DomainRuleException("The plot record has no CNIC, so the customer could never sign in. Correct the plot record first.");

        var open = await db.Requests.Where(r => r.PlotRef == plot.PlotRef
                && r.Status != RequestStatus.Completed && r.Status != RequestStatus.Cancelled)
            .Select(r => r.RequestNo).FirstOrDefaultAsync(ct);
        if (open != null) throw new DomainRuleException($"Request {open} is already open for this plot.");

        var plotNo = PlotIdentity.Code(plot.PlotNo);
        var block = PlotIdentity.Code(plot.Block);
        var account = await db.PortalAccounts.FirstOrDefaultAsync(a => a.PlotNo == plotNo && a.Block == block && a.Cnic == cnic, ct);
        var now = clock.UtcNow;
        var request = new ArchRequest
        {
            RequestNo = $"ADR-{clock.Today.Year}-{await db.NextRequestNumberAsync(ct):D5}",
            PlotRef = plot.PlotRef, ProjectId = plot.ProjectId, ProjectName = plot.ProjectName,
            PlotNo = plotNo, Block = block, PlotSize = plot.PlotSize.Trim(), PlotAreaSqft = plot.PlotAreaSqft,
            PlotCategory = plot.PlotCategory, CustomerName = plot.CustomerName, Cnic = cnic, ContactNo = plot.ContactNo,
            CoveredAreaSqft = coveredArea, Notes = Trimmed(notes), PortalAccountId = account?.Id,
            CreatedByStaffId = user.StaffId ?? throw new InvalidOperationException("Only staff create requests."),
            CreatedUtc = now, UpdatedUtc = now
        };
        Apply(request, design);
        request.NatureOfConstruction ??= plot.PlotCategory;
        var inHouse = design.DesignProcess == DesignProcess.InHouse;
        foreach (var t in await db.DocumentTypes.Where(t => t.Active && !(t.OutOfHouseOnly && inHouse)).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct))
            request.Documents.Add(new RequestDocument { DocumentTypeId = t.Id, Name = t.Name, Mandatory = t.Mandatory, UpdatedUtc = now });
        request.History.Add(new StatusHistory { Status = request.Status, ChangedBy = user.Name, ChangedUtc = now });
        db.Requests.Add(request);
        await db.SaveChangesAsync(ct);
        return request;
    }

    public async Task SetCoveredAreaAsync(int requestId, decimal? coveredArea, CancellationToken ct = default)
    {
        var r = await OpenRequestAsync(requestId, ct);
        if (coveredArea is <= 0) throw new DomainRuleException("The covered area must be more than zero.");
        if (r.PaymentStatus is PaymentStatus.ChallanGenerated or PaymentStatus.Paid)
            throw new DomainRuleException("The fee is already on a challan. Cancel the challan before changing the covered area.");
        r.CoveredAreaSqft = coveredArea;
        await notify.SaveAndPublishAsync(r, ct);
    }

    /// <summary>Also brings the checklist in line when the design moves between in-house and out-of-house.</summary>
    public async Task SetDesignAsync(int requestId, DesignInfo design, CancellationToken ct = default)
    {
        var r = await OpenRequestAsync(requestId, ct);
        Apply(r, design);
        foreach (var t in await db.DocumentTypes.Where(t => t.Active && t.OutOfHouseOnly).OrderBy(t => t.SortOrder).ToListAsync(ct))
        {
            var doc = r.Documents.FirstOrDefault(d => d.DocumentTypeId == t.Id);
            if (design.DesignProcess == DesignProcess.InHouse)
            {
                // A paper already received stays on record, but no longer holds the request up.
                if (doc is { CurrentFileId: null }) db.RequestDocuments.Remove(doc);
                else if (doc != null) doc.Mandatory = false;
            }
            else if (doc != null) doc.Mandatory = t.Mandatory;
            else r.Documents.Add(new RequestDocument { DocumentTypeId = t.Id, Name = t.Name, Mandatory = t.Mandatory, UpdatedUtc = clock.UtcNow });
        }
        r.UpdatedUtc = clock.UtcNow;
        await notify.SaveAndPublishAsync(r, ct);
    }

    private static void Apply(ArchRequest r, DesignInfo d)
    {
        if (!Enum.IsDefined(d.DesignProcess) || !Enum.IsDefined(d.DesignType) || !Enum.IsDefined(d.Urgency))
            throw new DomainRuleException("Choose the design process, design type and urgency.");
        string? Short(string? s, string label) => Trimmed(s) is { Length: > 200 }
            ? throw new DomainRuleException($"{label} is longer than 200 characters.") : Trimmed(s);
        r.NatureOfConstruction = Short(d.NatureOfConstruction, "Nature of construction");
        r.DesignProcess = d.DesignProcess;
        r.DesignType = d.DesignType;
        r.Urgency = d.Urgency;
        r.OptionalFeatures = Short(d.OptionalFeatures, "Optional features");
        r.ArchitectName = Short(d.ArchitectName, "Architect");
        r.ArchitectContact = Short(d.ArchitectContact, "Architect contact");
        r.EngineerName = Short(d.EngineerName, "Structural engineer");
        r.EngineerFirm = Short(d.EngineerFirm, "Engineering firm");
    }

    // ---- Documents ----

    public async Task AddDocumentAsync(int requestId, string name, bool mandatory, CancellationToken ct = default)
    {
        var r = await OpenRequestAsync(requestId, ct);
        name = Required(name, "Enter the document name.");
        if (r.Documents.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new DomainRuleException("That document is already on the checklist.");
        r.Documents.Add(new RequestDocument { Name = name, Mandatory = mandatory, UpdatedUtc = clock.UtcNow });
        await notify.SaveAndPublishAsync(r, ct);
    }

    public Task UploadByStaffAsync(int documentId, UploadedFile file, CancellationToken ct = default) =>
        UploadAsync(documentId, null, file, ct);

    public Task UploadByCustomerAsync(int documentId, int accountId, UploadedFile file, CancellationToken ct = default) =>
        UploadAsync(documentId, accountId, file, ct);

    private async Task UploadAsync(int documentId, int? accountId, UploadedFile file, CancellationToken ct)
    {
        var requestId = await db.RequestDocuments.Where(d => d.Id == documentId).Select(d => (int?)d.RequestId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();
        var r = accountId is { } a ? await CustomerRequestAsync(requestId, a, ct) : await OpenRequestAsync(requestId, ct);
        var doc = r.Documents.Single(d => d.Id == documentId);
        if (doc.Status == DocumentStatus.Accepted) throw new DomainRuleException("This document is already accepted.");
        if (doc.Status == DocumentStatus.UnderVerification) throw new DomainRuleException("This document is being checked. Wait for the result before replacing it.");

        var byCustomer = accountId != null;
        var stored = await files.StoreAsync(r, file, FileCategory.Document, byCustomer ? SenderType.Customer : SenderType.Staff, user.Name, ct);
        stored.RequestDocumentId = doc.Id;
        db.Files.Add(stored);
        doc.CurrentFile = stored;
        doc.Status = DocumentStatus.Uploaded;
        doc.Remarks = null;
        doc.UpdatedUtc = clock.UtcNow;
        if (byCustomer)
        {
            CustomerResponded(r);
            await notify.StaffAsync(r, $"{r.RequestNo}: {doc.Name} uploaded", $"{r.CustomerName} uploaded {stored.OriginalName}.", ct,
                StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer);
        }
        await notify.SaveAndPublishAsync(r, ct);
    }

    /// <summary>Marks everything the department does not hold as Pending and asks the customer for it.</summary>
    public async Task<int> RequestMissingAsync(int requestId, CancellationToken ct = default)
    {
        var r = await OpenRequestAsync(requestId, ct);
        var missing = MarkMissing(r);
        if (missing == 0) throw new DomainRuleException("Nothing is missing: every document is uploaded or already requested.");
        notify.Customer(r, "Documents needed", string.Join(", ", r.Documents.Where(d => d.Status == DocumentStatus.Pending).Select(d => d.Name)));
        if (r.Documents.Any(OwedByCustomer)) WaitForCustomer(r);
        await notify.SaveAndPublishAsync(r, ct);
        return missing;
    }

    internal int MarkMissing(ArchRequest r)
    {
        var missing = r.Documents.Where(d => d.Status == DocumentStatus.Required).ToList();
        foreach (var d in missing)
        {
            d.Status = DocumentStatus.Pending;
            d.UpdatedUtc = clock.UtcNow;
        }
        return missing.Count;
    }

    public async Task StartVerificationAsync(int documentId, CancellationToken ct = default)
    {
        var (r, doc) = await DocumentAsync(documentId, ct);
        if (doc.Status != DocumentStatus.Uploaded) throw new DomainRuleException("Only an uploaded document can be put under verification.");
        doc.Status = DocumentStatus.UnderVerification;
        doc.UpdatedUtc = clock.UtcNow;
        await notify.SaveAndPublishAsync(r, ct);
    }

    public async Task ReviewDocumentAsync(int documentId, bool accept, string? remarks, CancellationToken ct = default)
    {
        var (r, doc) = await DocumentAsync(documentId, ct);
        if (doc.Status is not (DocumentStatus.Uploaded or DocumentStatus.UnderVerification))
            throw new DomainRuleException("There is no uploaded file waiting to be checked.");
        if (!accept) remarks = Required(remarks, "Write a remark so the customer knows what to correct.");
        doc.Status = accept ? DocumentStatus.Accepted : DocumentStatus.Rejected;
        doc.Remarks = Trimmed(remarks);
        doc.UpdatedUtc = clock.UtcNow;
        notify.Customer(r, $"{doc.Name} {(accept ? "accepted" : "rejected")}", doc.Remarks);
        if (OwedByCustomer(doc)) WaitForCustomer(r);
        await notify.SaveAndPublishAsync(r, ct);
    }

    // ---- Communication ----

    public async Task SendByStaffAsync(int requestId, string body, bool needsAnswer, UploadedFile? attachment, CancellationToken ct = default)
    {
        var r = await OpenRequestAsync(requestId, ct);
        if (r.PortalAccountId == null || r.PaymentStatus != PaymentStatus.Paid)
            throw new DomainRuleException("Messages with the customer open once payment is verified.");
        var m = await NewMessageAsync(r, body, needsAnswer ? MessageKind.InformationRequest : MessageKind.Message, SenderType.Staff, attachment, ct);
        notify.Customer(r, needsAnswer ? "The department needs information from you" : "New message from the department", m.Body);
        if (needsAnswer) WaitForCustomer(r);
        await notify.SaveAndPublishAsync(r, ct);
    }

    public async Task SendByCustomerAsync(int requestId, int accountId, string body, int? replyToId, bool additionalInfo, UploadedFile? attachment, CancellationToken ct = default)
    {
        var r = await CustomerRequestAsync(requestId, accountId, ct);
        RequestMessage? question = null;
        if (replyToId != null)
            question = await db.Messages.FirstOrDefaultAsync(m => m.Id == replyToId && m.RequestId == r.Id
                && m.Kind == MessageKind.InformationRequest, ct) ?? throw new NotFoundException();

        var msg = await NewMessageAsync(r, body, additionalInfo ? MessageKind.AdditionalInformation : MessageKind.Message, SenderType.Customer, attachment, ct);
        msg.ReplyToId = question?.Id;
        if (question != null) question.AnsweredUtc ??= clock.UtcNow;
        await db.Messages.Where(m => m.RequestId == r.Id && m.Kind == MessageKind.InformationRequest).LoadAsync(ct);
        CustomerResponded(r);
        await notify.StaffAsync(r, $"{r.RequestNo}: {(question != null ? "answer" : "message")} from {r.CustomerName}", msg.Body, ct, StaffRole.ArchitectDepartment);
        await notify.SaveAndPublishAsync(r, ct);
    }

    private async Task<RequestMessage> NewMessageAsync(ArchRequest r, string body, MessageKind kind, SenderType sender, UploadedFile? attachment, CancellationToken ct)
    {
        body = Required(body, "Write a message.");
        if (body.Length > 4000) throw new DomainRuleException("The message is longer than 4,000 characters.");
        var m = new RequestMessage { RequestId = r.Id, Kind = kind, SenderType = sender, SenderName = user.Name, Body = body, SentUtc = clock.UtcNow };
        if (attachment != null) m.Attachment = await files.StoreAsync(r, attachment, FileCategory.MessageAttachment, sender, user.Name, ct);
        db.Messages.Add(m);
        return m;
    }

    // ---- Status and drawings ----

    public async Task ChangeStatusAsync(int requestId, RequestStatus to, string? note, CancellationToken ct = default)
    {
        var r = await OpenRequestAsync(requestId, ct);
        if (!NextStatuses(r.Status).Contains(to)) throw new DomainRuleException("The request cannot move to that status from where it is now.");
        if (to == RequestStatus.Cancelled)
        {
            note = Required(note, "Give a reason for cancelling the request.");
            foreach (var c in await db.Challans.Where(c => c.RequestId == r.Id && c.Status == PaymentStatus.ChallanGenerated).ToListAsync(ct))
            {
                c.Status = PaymentStatus.Cancelled;
                c.CancelReason = "Request cancelled";
                r.PaymentStatus = PaymentStatus.Cancelled;
            }
        }
        if (to == RequestStatus.DrawingInProgress)
        {
            if (r.PaymentStatus != PaymentStatus.Paid) throw new DomainRuleException("Drawing work starts only after payment is verified.");
            var waiting = r.Documents.Where(d => d.Mandatory && d.Status != DocumentStatus.Accepted).Select(d => d.Name).ToList();
            if (waiting.Count > 0) throw new DomainRuleException($"These mandatory documents are not accepted yet: {string.Join(", ", waiting)}.");
        }
        SetStatus(r, to, note);
        await notify.SaveAndPublishAsync(r, ct);
    }

    public async Task UploadDrawingAsync(int requestId, string title, Discipline discipline, bool share, UploadedFile file, CancellationToken ct = default)
    {
        var r = await OpenRequestAsync(requestId, ct);
        title = Required(title, "Enter a title for the drawing.");
        if (!Enum.IsDefined(discipline)) throw new DomainRuleException("Choose a discipline.");
        if (r.Status is not (RequestStatus.DrawingInProgress or RequestStatus.DrawingUploaded))
            throw new DomainRuleException("Move the request to Drawing in progress before uploading drawings.");
        var version = await db.Drawings.Where(d => d.RequestId == r.Id && d.Title == title).MaxAsync(d => (int?)d.Version, ct) ?? 0;
        var stored = await files.StoreAsync(r, file, FileCategory.Drawing, SenderType.Staff, user.Name, ct);
        db.Drawings.Add(new Drawing { RequestId = r.Id, Title = title, Version = version + 1, Discipline = discipline, SharedWithCustomer = share, File = stored });
        if (share)
        {
            if (r.Status != RequestStatus.DrawingUploaded) SetStatus(r, RequestStatus.DrawingUploaded, title);
            else notify.Customer(r, "New drawing available", $"{title}, version {version + 1}");
        }
        await notify.SaveAndPublishAsync(r, ct);
    }

    internal void SetStatus(ArchRequest r, RequestStatus to, string? note)
    {
        r.Status = to;
        r.UpdatedUtc = clock.UtcNow;
        r.History.Add(new StatusHistory { Status = to, Note = Trimmed(note), ChangedBy = user.Name, ChangedUtc = clock.UtcNow });
        notify.Customer(r, $"Request {r.RequestNo}: {to.Label()}", note);
    }

    internal void WaitForCustomer(ArchRequest r)
    {
        if (r.Status is RequestStatus.PaymentVerified or RequestStatus.UnderReview)
            SetStatus(r, RequestStatus.AwaitingCustomer, null);
    }

    /// <summary>An optional document never holds a request up.</summary>
    internal static bool OwedByCustomer(RequestDocument d) => d is { Mandatory: true, Status: DocumentStatus.Pending or DocumentStatus.Rejected };

    /// <summary>Moves on once nothing is left for the customer to do.</summary>
    private void CustomerResponded(ArchRequest r)
    {
        r.UpdatedUtc = clock.UtcNow;
        if (r.Status is not (RequestStatus.AwaitingCustomer or RequestStatus.PaymentVerified)) return;
        var owesDocuments = r.Documents.Any(OwedByCustomer);
        var owesAnswers = r.Messages.Any(m => m.Kind == MessageKind.InformationRequest && m.AnsweredUtc == null);
        if (!owesDocuments && !owesAnswers) SetStatus(r, RequestStatus.UnderReview, "Customer has responded");
        else if (r.Status == RequestStatus.PaymentVerified) SetStatus(r, RequestStatus.AwaitingCustomer, null);
    }

    // ---- Loading ----

    internal async Task<ArchRequest> OpenRequestAsync(int id, CancellationToken ct)
    {
        var r = await db.Requests.Include(x => x.Documents).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (r.IsClosed) throw new DomainRuleException($"Request {r.RequestNo} is {r.Status.Label().ToLowerInvariant()} and can no longer be changed.");
        await db.Messages.Where(m => m.RequestId == id && m.Kind == MessageKind.InformationRequest).LoadAsync(ct);
        return r;
    }

    /// <summary>A customer reaches only their own request, and works on it only once it is paid.</summary>
    private async Task<ArchRequest> CustomerRequestAsync(int id, int accountId, CancellationToken ct)
    {
        var r = await OpenRequestAsync(id, ct);
        if (r.PortalAccountId != accountId) throw new NotFoundException();
        if (r.PaymentStatus != PaymentStatus.Paid) throw new DomainRuleException("This opens once your payment is verified.");
        return r;
    }

    private async Task<(ArchRequest, RequestDocument)> DocumentAsync(int documentId, CancellationToken ct)
    {
        var requestId = await db.RequestDocuments.Where(d => d.Id == documentId).Select(d => (int?)d.RequestId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();
        var r = await OpenRequestAsync(requestId, ct);
        return (r, r.Documents.Single(d => d.Id == documentId));
    }

    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Required(string? s, string message) => Trimmed(s) ?? throw new DomainRuleException(message);
}
