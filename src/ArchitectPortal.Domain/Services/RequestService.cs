using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

public record DesignInfo(
    string? NatureOfConstruction = null,
    DesignProcess DesignProcess = DesignProcess.InHouse,
    DesignType DesignType = DesignType.New,
    Urgency Urgency = Urgency.None,
    string? OptionalFeatures = null,
    string? ArchitectName = null,
    string? ArchitectContact = null,
    string? EngineerName = null,
    string? EngineerFirm = null
);

/// <summary>Everything that happens to a request apart from money.</summary>
public class RequestService
{
    /// <summary>Status changes a person can make by hand. The rest follow from payments, uploads and answers.</summary>
    private static readonly Dictionary<RequestStatus, RequestStatus[]> ManualMoves = new()
    {
        [RequestStatus.RequestGenerated] = [RequestStatus.Cancelled],
        [RequestStatus.AwaitingPayment] = [RequestStatus.Cancelled],
        [RequestStatus.PaymentVerified] =
        [
            RequestStatus.UnderReview,
            RequestStatus.DrawingInProgress,
            RequestStatus.Cancelled,
        ],
        [RequestStatus.AwaitingCustomer] =
        [
            RequestStatus.UnderReview,
            RequestStatus.DrawingInProgress,
            RequestStatus.Cancelled,
        ],
        [RequestStatus.UnderReview] = [RequestStatus.DrawingInProgress, RequestStatus.Cancelled],
        [RequestStatus.DrawingInProgress] = [RequestStatus.UnderReview, RequestStatus.Cancelled],
        [RequestStatus.DrawingUploaded] = [RequestStatus.DrawingInProgress, RequestStatus.Completed],
        [RequestStatus.Completed] = [],
        [RequestStatus.Cancelled] = [],
    };

    private readonly IPortalDb _db;
    private readonly IPlotDirectory _plots;
    private readonly FileService _files;
    private readonly NotificationService _notify;
    private readonly PortalClock _clock;
    private readonly ICurrentUser _user;

    public RequestService(
        IPortalDb db,
        IPlotDirectory plots,
        FileService files,
        NotificationService notify,
        PortalClock clock,
        ICurrentUser user
    )
    {
        _db = db;
        _plots = plots;
        _files = files;
        _notify = notify;
        _clock = clock;
        _user = user;
    }

    public static IReadOnlyList<RequestStatus> NextStatuses(RequestStatus from) => ManualMoves[from];

    public async Task<ArchRequest> CreateAsync(
        string plotRef,
        decimal? coveredArea,
        string? notes,
        DesignInfo design,
        CancellationToken ct = default
    )
    {
        if (coveredArea is <= 0)
        {
            throw new DomainRuleException("The covered area must be more than zero.");
        }

        var plot = await _plots.FindAsync(plotRef, ct);
        if (plot == null)
        {
            throw new DomainRuleException("That plot was not found in the plot records.");
        }

        var cnic = PlotIdentity.Cnic(plot.Cnic);
        if (cnic.Length == 0)
        {
            throw new DomainRuleException(
                "The plot record has no CNIC, so the customer could never sign in. Correct the plot record first."
            );
        }

        var open = await _db
            .Requests.Where(r =>
                r.PlotRef == plot.PlotRef && r.Status != RequestStatus.Completed && r.Status != RequestStatus.Cancelled
            )
            .Select(r => r.RequestNo)
            .FirstOrDefaultAsync(ct);
        if (open != null)
        {
            throw new DomainRuleException($"Request {open} is already open for this plot.");
        }

        var plotNo = PlotIdentity.Code(plot.PlotNo);
        var block = PlotIdentity.Block(plot.Block);
        var account = await _db.PortalAccounts.FirstOrDefaultAsync(
            a => a.PlotNo == plotNo && a.Block == block && a.Cnic == cnic,
            ct
        );
        if (_user.StaffId == null)
        {
            throw new InvalidOperationException("Only staff create requests.");
        }

        var now = _clock.UtcNow;
        var request = new ArchRequest
        {
            RequestNo = $"ADR-{_clock.Today.Year}-{await _db.NextRequestNumberAsync(ct):D5}",
            PlotRef = plot.PlotRef,
            ProjectId = plot.ProjectId,
            ProjectName = plot.ProjectName,
            PlotNo = plotNo,
            Block = block,
            PlotSize = plot.PlotSize.Trim(),
            PlotAreaSqft = plot.PlotAreaSqft,
            PlotCategory = plot.PlotCategory,
            CustomerName = plot.CustomerName,
            Cnic = cnic,
            ContactNo = plot.ContactNo,
            CoveredAreaSqft = coveredArea,
            Notes = Trimmed(notes),
            PortalAccountId = account?.Id,
            CreatedByStaffId = _user.StaffId.Value,
            CreatedUtc = now,
            UpdatedUtc = now,
        };
        Apply(request, design);
        request.NatureOfConstruction ??= plot.PlotCategory;
        var inHouse = design.DesignProcess == DesignProcess.InHouse;
        foreach (
            var documentType in await _db
                .DocumentTypes.Where(t => t.Active && !(t.OutOfHouseOnly && inHouse))
                .OrderBy(t => t.SortOrder)
                .ThenBy(t => t.Name)
                .ToListAsync(ct)
        )
        {
            request.Documents.Add(
                new RequestDocument
                {
                    DocumentTypeId = documentType.Id,
                    Name = documentType.Name,
                    Mandatory = documentType.Mandatory,
                    UpdatedUtc = now,
                }
            );
        }

        request.History.Add(
            new StatusHistory
            {
                Status = request.Status,
                ChangedBy = _user.Name,
                ChangedUtc = now,
            }
        );
        _db.Requests.Add(request);
        await _db.SaveChangesAsync(ct);
        return request;
    }

    public async Task SetCoveredAreaAsync(int requestId, decimal? coveredArea, CancellationToken ct = default)
    {
        var request = await OpenRequestAsync(requestId, ct);
        if (coveredArea is <= 0)
        {
            throw new DomainRuleException("The covered area must be more than zero.");
        }

        if (request.PaymentStatus is PaymentStatus.ChallanGenerated or PaymentStatus.Paid)
        {
            throw new DomainRuleException(
                "The fee is already on a challan. Cancel the challan before changing the covered area."
            );
        }

        request.CoveredAreaSqft = coveredArea;
        await _notify.SaveAndPublishAsync(request, ct);
    }

    /// <summary>Also brings the checklist in line when the design moves between in-house and out-of-house.</summary>
    public async Task SetDesignAsync(int requestId, DesignInfo design, CancellationToken ct = default)
    {
        var request = await OpenRequestAsync(requestId, ct);
        Apply(request, design);
        foreach (
            var documentType in await _db
                .DocumentTypes.Where(t => t.Active && t.OutOfHouseOnly)
                .OrderBy(t => t.SortOrder)
                .ToListAsync(ct)
        )
        {
            var doc = request.Documents.FirstOrDefault(d => d.DocumentTypeId == documentType.Id);
            if (design.DesignProcess == DesignProcess.InHouse)
            {
                // A paper already received stays on record, but no longer holds the request up.
                if (doc != null && doc.CurrentFileId == null)
                {
                    _db.RequestDocuments.Remove(doc);
                }
                else if (doc != null)
                {
                    doc.Mandatory = false;
                }
            }
            else if (doc != null)
            {
                doc.Mandatory = documentType.Mandatory;
            }
            else
            {
                request.Documents.Add(
                    new RequestDocument
                    {
                        DocumentTypeId = documentType.Id,
                        Name = documentType.Name,
                        Mandatory = documentType.Mandatory,
                        UpdatedUtc = _clock.UtcNow,
                    }
                );
            }
        }

        request.UpdatedUtc = _clock.UtcNow;
        await _notify.SaveAndPublishAsync(request, ct);
    }

    private static void Apply(ArchRequest request, DesignInfo design)
    {
        if (
            !Enum.IsDefined(design.DesignProcess)
            || !Enum.IsDefined(design.DesignType)
            || !Enum.IsDefined(design.Urgency)
        )
        {
            throw new DomainRuleException("Choose the design process, design type and urgency.");
        }

        request.NatureOfConstruction = Short(design.NatureOfConstruction, "Nature of construction");
        request.DesignProcess = design.DesignProcess;
        request.DesignType = design.DesignType;
        request.Urgency = design.Urgency;
        request.OptionalFeatures = Short(design.OptionalFeatures, "Optional features");
        request.ArchitectName = Short(design.ArchitectName, "Architect");
        request.ArchitectContact = Short(design.ArchitectContact, "Architect contact");
        request.EngineerName = Short(design.EngineerName, "Structural engineer");
        request.EngineerFirm = Short(design.EngineerFirm, "Engineering firm");
    }

    private static string? Short(string? value, string label)
    {
        var text = Trimmed(value);
        if (text != null && text.Length > 200)
        {
            throw new DomainRuleException($"{label} is longer than 200 characters.");
        }

        return text;
    }

    // ---- Documents ----

    public async Task AddDocumentAsync(int requestId, string name, bool mandatory, CancellationToken ct = default)
    {
        var request = await OpenRequestAsync(requestId, ct);
        name = Required(name, "Enter the document name.");
        if (request.Documents.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainRuleException("That document is already on the checklist.");
        }

        request.Documents.Add(
            new RequestDocument
            {
                Name = name,
                Mandatory = mandatory,
                UpdatedUtc = _clock.UtcNow,
            }
        );
        await _notify.SaveAndPublishAsync(request, ct);
    }

    public Task UploadByStaffAsync(int documentId, UploadedFile file, CancellationToken ct = default)
    {
        return UploadAsync(documentId, null, file, ct);
    }

    public Task UploadByCustomerAsync(int documentId, int accountId, UploadedFile file, CancellationToken ct = default)
    {
        return UploadAsync(documentId, accountId, file, ct);
    }

    private async Task UploadAsync(int documentId, int? accountId, UploadedFile file, CancellationToken ct)
    {
        var requestId = await RequestIdOfAsync(documentId, ct);
        var request =
            accountId == null
                ? await OpenRequestAsync(requestId, ct)
                : await CustomerRequestAsync(requestId, accountId.Value, ct);
        var doc = request.Documents.Single(d => d.Id == documentId);
        if (doc.Status == DocumentStatus.Accepted)
        {
            throw new DomainRuleException("This document is already accepted.");
        }

        if (doc.Status == DocumentStatus.UnderVerification)
        {
            throw new DomainRuleException("This document is being checked. Wait for the result before replacing it.");
        }

        var byCustomer = accountId != null;
        var stored = await _files.StoreAsync(
            request,
            file,
            FileCategory.Document,
            byCustomer ? SenderType.Customer : SenderType.Staff,
            _user.Name,
            ct
        );
        stored.RequestDocumentId = doc.Id;
        _db.Files.Add(stored);
        doc.CurrentFile = stored;
        doc.Status = DocumentStatus.Uploaded;
        doc.Remarks = null;
        doc.UpdatedUtc = _clock.UtcNow;
        if (byCustomer)
        {
            CustomerResponded(request);
            await _notify.StaffAsync(
                request,
                $"{request.RequestNo}: {doc.Name} uploaded",
                $"{request.CustomerName} uploaded {stored.OriginalName}.",
                ct,
                StaffRole.ArchitectDepartment,
                StaffRole.DocumentVerificationOfficer
            );
        }

        await _notify.SaveAndPublishAsync(request, ct);
    }

    /// <summary>Marks everything the department does not hold as Pending and asks the customer for it.</summary>
    public async Task<int> RequestMissingAsync(int requestId, CancellationToken ct = default)
    {
        var request = await OpenRequestAsync(requestId, ct);
        var missing = MarkMissing(request);
        if (missing == 0)
        {
            throw new DomainRuleException("Nothing is missing: every document is uploaded or already requested.");
        }

        _notify.Customer(
            request,
            "Documents needed",
            string.Join(", ", request.Documents.Where(d => d.Status == DocumentStatus.Pending).Select(d => d.Name))
        );
        if (request.Documents.Any(OwedByCustomer))
        {
            WaitForCustomer(request);
        }

        await _notify.SaveAndPublishAsync(request, ct);
        return missing;
    }

    internal int MarkMissing(ArchRequest request)
    {
        var missing = request.Documents.Where(d => d.Status == DocumentStatus.Required).ToList();
        foreach (var document in missing)
        {
            document.Status = DocumentStatus.Pending;
            document.UpdatedUtc = _clock.UtcNow;
        }

        return missing.Count;
    }

    public async Task StartVerificationAsync(int documentId, CancellationToken ct = default)
    {
        var request = await OpenRequestAsync(await RequestIdOfAsync(documentId, ct), ct);
        var doc = request.Documents.Single(d => d.Id == documentId);
        if (doc.Status != DocumentStatus.Uploaded)
        {
            throw new DomainRuleException("Only an uploaded document can be put under verification.");
        }

        doc.Status = DocumentStatus.UnderVerification;
        doc.UpdatedUtc = _clock.UtcNow;
        await _notify.SaveAndPublishAsync(request, ct);
    }

    public async Task ReviewDocumentAsync(int documentId, bool accept, string? remarks, CancellationToken ct = default)
    {
        var request = await OpenRequestAsync(await RequestIdOfAsync(documentId, ct), ct);
        var doc = request.Documents.Single(d => d.Id == documentId);
        if (doc.Status is not (DocumentStatus.Uploaded or DocumentStatus.UnderVerification))
        {
            throw new DomainRuleException("There is no uploaded file waiting to be checked.");
        }

        if (!accept)
        {
            remarks = Required(remarks, "Write a remark so the customer knows what to correct.");
        }

        doc.Status = accept ? DocumentStatus.Accepted : DocumentStatus.Rejected;
        doc.Remarks = Trimmed(remarks);
        doc.UpdatedUtc = _clock.UtcNow;
        _notify.Customer(request, $"{doc.Name} {(accept ? "accepted" : "rejected")}", doc.Remarks);
        if (OwedByCustomer(doc))
        {
            WaitForCustomer(request);
        }

        await _notify.SaveAndPublishAsync(request, ct);
    }

    // ---- Communication ----

    public async Task SendByStaffAsync(
        int requestId,
        string body,
        bool needsAnswer,
        UploadedFile? attachment,
        CancellationToken ct = default
    )
    {
        var request = await OpenRequestAsync(requestId, ct);
        if (request.PortalAccountId == null || request.PaymentStatus != PaymentStatus.Paid)
        {
            throw new DomainRuleException("Messages with the customer open once payment is verified.");
        }

        var message = await NewMessageAsync(
            request,
            body,
            needsAnswer ? MessageKind.InformationRequest : MessageKind.Message,
            SenderType.Staff,
            attachment,
            ct
        );
        _notify.Customer(
            request,
            needsAnswer ? "The department needs information from you" : "New message from the department",
            message.Body
        );
        if (needsAnswer)
        {
            WaitForCustomer(request);
        }

        await _notify.SaveAndPublishAsync(request, ct);
    }

    public async Task SendByCustomerAsync(
        int requestId,
        int accountId,
        string body,
        int? replyToId,
        bool additionalInfo,
        UploadedFile? attachment,
        CancellationToken ct = default
    )
    {
        var request = await CustomerRequestAsync(requestId, accountId, ct);
        RequestMessage? question = null;
        if (replyToId != null)
        {
            question = await _db.Messages.FirstOrDefaultAsync(
                m => m.Id == replyToId && m.RequestId == request.Id && m.Kind == MessageKind.InformationRequest,
                ct
            );
            if (question == null)
            {
                throw new NotFoundException();
            }
        }

        var msg = await NewMessageAsync(
            request,
            body,
            additionalInfo ? MessageKind.AdditionalInformation : MessageKind.Message,
            SenderType.Customer,
            attachment,
            ct
        );
        msg.ReplyToId = question?.Id;
        if (question != null)
        {
            question.AnsweredUtc ??= _clock.UtcNow;
        }

        await _db
            .Messages.Where(m => m.RequestId == request.Id && m.Kind == MessageKind.InformationRequest)
            .LoadAsync(ct);
        CustomerResponded(request);
        await _notify.StaffAsync(
            request,
            $"{request.RequestNo}: {(question != null ? "answer" : "message")} from {request.CustomerName}",
            msg.Body,
            ct,
            StaffRole.ArchitectDepartment
        );
        await _notify.SaveAndPublishAsync(request, ct);
    }

    private async Task<RequestMessage> NewMessageAsync(
        ArchRequest request,
        string body,
        MessageKind kind,
        SenderType sender,
        UploadedFile? attachment,
        CancellationToken ct
    )
    {
        body = Required(body, "Write a message.");
        if (body.Length > 4000)
        {
            throw new DomainRuleException("The message is longer than 4,000 characters.");
        }

        var message = new RequestMessage
        {
            RequestId = request.Id,
            Kind = kind,
            SenderType = sender,
            SenderName = _user.Name,
            Body = body,
            SentUtc = _clock.UtcNow,
        };
        if (attachment != null)
        {
            message.Attachment = await _files.StoreAsync(
                request,
                attachment,
                FileCategory.MessageAttachment,
                sender,
                _user.Name,
                ct
            );
        }

        _db.Messages.Add(message);
        return message;
    }

    // ---- Status and drawings ----

    public async Task ChangeStatusAsync(int requestId, RequestStatus to, string? note, CancellationToken ct = default)
    {
        var request = await OpenRequestAsync(requestId, ct);
        if (!NextStatuses(request.Status).Contains(to))
        {
            throw new DomainRuleException("The request cannot move to that status from where it is now.");
        }

        if (to == RequestStatus.Cancelled)
        {
            note = Required(note, "Give a reason for cancelling the request.");
            foreach (
                var challan in await _db
                    .Challans.Where(c => c.RequestId == request.Id && c.Status == PaymentStatus.ChallanGenerated)
                    .ToListAsync(ct)
            )
            {
                challan.Status = PaymentStatus.Cancelled;
                challan.CancelReason = "Request cancelled";
                request.PaymentStatus = PaymentStatus.Cancelled;
            }
        }

        if (to == RequestStatus.DrawingInProgress)
        {
            if (request.PaymentStatus != PaymentStatus.Paid)
            {
                throw new DomainRuleException("Drawing work starts only after payment is verified.");
            }

            var waiting = request
                .Documents.Where(d => d.Mandatory && d.Status != DocumentStatus.Accepted)
                .Select(d => d.Name)
                .ToList();
            if (waiting.Count > 0)
            {
                throw new DomainRuleException(
                    $"These mandatory documents are not accepted yet: {string.Join(", ", waiting)}."
                );
            }
        }

        SetStatus(request, to, note);
        await _notify.SaveAndPublishAsync(request, ct);
    }

    public async Task UploadDrawingAsync(
        int requestId,
        string title,
        Discipline discipline,
        bool share,
        UploadedFile file,
        CancellationToken ct = default
    )
    {
        var request = await OpenRequestAsync(requestId, ct);
        title = Required(title, "Enter a title for the drawing.");
        if (!Enum.IsDefined(discipline))
        {
            throw new DomainRuleException("Choose a discipline.");
        }

        if (request.Status is not (RequestStatus.DrawingInProgress or RequestStatus.DrawingUploaded))
        {
            throw new DomainRuleException("Move the request to Drawing in progress before uploading drawings.");
        }

        var version = await _db
            .Drawings.Where(d => d.RequestId == request.Id && d.Title == title)
            .MaxAsync(d => (int?)d.Version, ct)
            ?? 0;
        var stored = await _files.StoreAsync(request, file, FileCategory.Drawing, SenderType.Staff, _user.Name, ct);
        _db.Drawings.Add(
            new Drawing
            {
                RequestId = request.Id,
                Title = title,
                Version = version + 1,
                Discipline = discipline,
                SharedWithCustomer = share,
                File = stored,
            }
        );
        if (share)
        {
            if (request.Status != RequestStatus.DrawingUploaded)
            {
                SetStatus(request, RequestStatus.DrawingUploaded, title);
            }
            else
            {
                _notify.Customer(request, "New drawing available", $"{title}, version {version + 1}");
            }
        }

        await _notify.SaveAndPublishAsync(request, ct);
    }

    internal void SetStatus(ArchRequest request, RequestStatus to, string? note)
    {
        request.Status = to;
        request.UpdatedUtc = _clock.UtcNow;
        request.History.Add(
            new StatusHistory
            {
                Status = to,
                Note = Trimmed(note),
                ChangedBy = _user.Name,
                ChangedUtc = _clock.UtcNow,
            }
        );
        _notify.Customer(request, $"Request {request.RequestNo}: {to.Label()}", note);
    }

    internal void WaitForCustomer(ArchRequest request)
    {
        if (request.Status is RequestStatus.PaymentVerified or RequestStatus.UnderReview)
        {
            SetStatus(request, RequestStatus.AwaitingCustomer, null);
        }
    }

    /// <summary>An optional document never holds a request up.</summary>
    internal static bool OwedByCustomer(RequestDocument document)
    {
        var missing = document.Status == DocumentStatus.Pending || document.Status == DocumentStatus.Rejected;
        return document.Mandatory && missing;
    }

    /// <summary>Moves on once nothing is left for the customer to do.</summary>
    private void CustomerResponded(ArchRequest request)
    {
        request.UpdatedUtc = _clock.UtcNow;
        if (request.Status is not (RequestStatus.AwaitingCustomer or RequestStatus.PaymentVerified))
        {
            return;
        }

        var owesDocuments = request.Documents.Any(OwedByCustomer);
        var owesAnswers = request.Messages.Any(m => m.Kind == MessageKind.InformationRequest && m.AnsweredUtc == null);
        if (!owesDocuments && !owesAnswers)
        {
            SetStatus(request, RequestStatus.UnderReview, "Customer has responded");
        }
        else if (request.Status == RequestStatus.PaymentVerified)
        {
            SetStatus(request, RequestStatus.AwaitingCustomer, null);
        }
    }

    // ---- Loading ----

    internal async Task<ArchRequest> OpenRequestAsync(int id, CancellationToken ct)
    {
        var request = await _db.Requests.Include(x => x.Documents).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (request == null)
        {
            throw new NotFoundException();
        }

        if (request.IsClosed)
        {
            throw new DomainRuleException(
                $"Request {request.RequestNo} is {request.Status.Label().ToLowerInvariant()} and can no longer be changed."
            );
        }

        await _db.Messages.Where(m => m.RequestId == id && m.Kind == MessageKind.InformationRequest).LoadAsync(ct);
        return request;
    }

    /// <summary>A customer reaches only their own request, and works on it only once it is paid.</summary>
    private async Task<ArchRequest> CustomerRequestAsync(int id, int accountId, CancellationToken ct)
    {
        var request = await OpenRequestAsync(id, ct);
        if (request.PortalAccountId != accountId)
        {
            throw new NotFoundException();
        }

        if (request.PaymentStatus != PaymentStatus.Paid)
        {
            throw new DomainRuleException("This opens once your payment is verified.");
        }

        return request;
    }

    private async Task<int> RequestIdOfAsync(int documentId, CancellationToken ct)
    {
        var document = await _db.RequestDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document == null)
        {
            throw new NotFoundException();
        }

        return document.RequestId;
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Required(string? value, string message)
    {
        var text = Trimmed(value);
        if (text == null)
        {
            throw new DomainRuleException(message);
        }

        return text;
    }
}
