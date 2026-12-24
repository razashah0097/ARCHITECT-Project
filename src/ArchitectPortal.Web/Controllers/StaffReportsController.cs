using System.Text;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff/reports")]
[StaffOnly(StaffRole.DepartmentHead, StaffRole.SystemAdministrator, StaffRole.AccountsDepartment)]
public class StaffReportsController : Controller
{
    private readonly IPortalDb _db;
    private readonly PortalClock _clock;

    public StaffReportsController(IPortalDb db, PortalClock clock)
    {
        _db = db;
        _clock = clock;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var (firstDay, lastDay) = Range(from, to);
        var start = _clock.StartOfDayUtc(firstDay);
        var end = _clock.StartOfDayUtc(lastDay.AddDays(1));
        var requests = await _db
            .Requests.AsNoTracking()
            .Where(r => r.CreatedUtc >= start && r.CreatedUtc < end)
            .GroupBy(r => r.ProjectName)
            .Select(g => new
            {
                g.Key,
                Total = g.Count(),
                Paid = g.Count(r => r.PaymentStatus == PaymentStatus.Paid),
                Done = g.Count(r => r.Status == RequestStatus.Completed),
            })
            .ToListAsync(ct);
        var money = await _db
            .Challans.AsNoTracking()
            .Where(c => c.Status == PaymentStatus.Paid && c.DepositDate >= firstDay && c.DepositDate <= lastDay)
            .GroupBy(c => c.Request!.ProjectName)
            .Select(g => new { g.Key, Sum = g.Sum(c => c.Amount) })
            .ToListAsync(ct);

        // A project can have money without new requests in this period, and the other way round.
        var projects = requests.Select(r => r.Key).Union(money.Select(m => m.Key)).Order();
        var rows = new List<ReportRow>();
        foreach (var project in projects)
        {
            var counts = requests.FirstOrDefault(r => r.Key == project);
            var collected = money.FirstOrDefault(m => m.Key == project);
            rows.Add(
                new ReportRow(project, counts?.Total ?? 0, counts?.Paid ?? 0, counts?.Done ?? 0, collected?.Sum ?? 0)
            );
        }

        return View(new ReportPage(firstDay, lastDay, rows));
    }

    [HttpGet("requests.csv")]
    public async Task<IActionResult> Csv(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var (firstDay, lastDay) = Range(from, to);
        var start = _clock.StartOfDayUtc(firstDay);
        var end = _clock.StartOfDayUtc(lastDay.AddDays(1));
        var rows = await _db
            .Requests.AsNoTracking()
            .Include(r => r.Challans)
            .Where(r => r.CreatedUtc >= start && r.CreatedUtc < end)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);
        var csv = new StringBuilder(
            "Request,Created,Project,Block,Plot,Size,Customer,Status,Payment,Challan,Amount,Deposit date\r\n"
        );
        foreach (var request in rows)
        {
            // The paid challan, or else the newest one.
            var challan = request
                .Challans.OrderByDescending(c => c.Status == PaymentStatus.Paid)
                .ThenByDescending(c => c.Id)
                .FirstOrDefault();
            var cells = new[]
            {
                request.RequestNo,
                _clock.ToLocal(request.CreatedUtc).ToString("yyyy-MM-dd"),
                request.ProjectName,
                request.Block,
                request.PlotNo,
                request.PlotSize,
                request.CustomerName,
                request.Status.Label(),
                request.PaymentStatus.Label(),
                challan?.ChallanNo ?? "",
                challan?.Amount.ToString("0.##") ?? "",
                challan?.DepositDate?.ToString("yyyy-MM-dd") ?? "",
            };
            csv.Append(string.Join(",", cells.Select(Cell)));
            csv.Append("\r\n");
        }

        // Excel needs the mark at the start of the file to read names in other scripts correctly.
        var mark = Encoding.UTF8.GetPreamble();
        var text = Encoding.UTF8.GetBytes(csv.ToString());
        var fileName = $"requests-{firstDay:yyyy-MM-dd}-to-{lastDay:yyyy-MM-dd}.csv";
        return File(mark.Concat(text).ToArray(), "text/csv", fileName);
    }

    private (DateOnly, DateOnly) Range(DateOnly? from, DateOnly? to)
    {
        var lastDay = to ?? _clock.Today;
        var firstDay = from ?? new DateOnly(lastDay.Year, lastDay.Month, 1);
        return firstDay <= lastDay ? (firstDay, lastDay) : (lastDay, firstDay);
    }

    /// <summary>The leading quote stops Excel from running a cell that begins like a formula.</summary>
    private static string Cell(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0]))
        {
            value = "'" + value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
