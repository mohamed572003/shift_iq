using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using System.Text;
using System.Globalization;

namespace ShiftIQ.API.Controllers;

[ApiController, Authorize(Roles="CompanyAdmin,HR"), Route("api/reports/attendance")]
public sealed class ReportsController(AppDbContext db) : ControllerBase
{
    private static readonly TimeZoneInfo Egypt = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
    private static DateTime Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Egypt);
    private static DateTime Utc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Egypt);

    public sealed record Entry(int EmployeeId,string Employee,int DepartmentId,string Department,
        int BranchId,string Branch,int AssignmentId,DateOnly Date,string Status,
        DateTime? CheckInUtc,DateTime? CheckOutUtc,int WorkedMinutes,int OvertimeMinutes);

    private static object Totals(IEnumerable<Entry> rows) => new
    {
        present=rows.Count(x=>x.CheckInUtc!=null),
        late=rows.Count(x=>x.Status=="Late"),
        absent=rows.Count(x=>x.Status=="Absent"),
        approvedLeave=rows.Count(x=>x.Status=="Approved Leave"),
        workedMinutes=rows.Sum(x=>(long)x.WorkedMinutes),
        overtimeMinutes=rows.Sum(x=>(long)x.OvertimeMinutes)
    };

    [HttpGet]
    [HttpGet("export")]
    public async Task<IActionResult> Attendance([FromQuery] DateOnly? from,[FromQuery] DateOnly? to,
        int? employeeId,int? departmentId,int? branchId,CancellationToken ct)
    {
        if (from==null || to==null || from>to || to.Value.DayNumber-from.Value.DayNumber>=366 ||
            from.Value.Year<1900 || to.Value.Year>9998 || employeeId is <=0 || departmentId is <=0 || branchId is <=0)
            return BadRequest("Provide from and to (yyyy-MM-dd, 1-366 days) and positive filter IDs.");
        int tenant=int.Parse(User.FindFirst("companyId")!.Value);
        var now=Local(DateTime.UtcNow);
        var start=from.Value.ToDateTime(TimeOnly.MinValue);
        var end=to.Value.ToDateTime(TimeOnly.MinValue).AddDays(1);
        var company=await db.Companies.AsNoTracking().SingleAsync(c=>c.CompanyId==tenant,ct);
        var query=db.ShiftAssignments.AsNoTracking().Where(a=>
            a.Shift.CompanyId==tenant && a.Employee.User.CompanyId==tenant &&
            a.Employee.Department.Branch.CompanyId==tenant &&
            a.EffectiveFrom<end && (a.EffectiveTo==null || a.EffectiveTo>=start));
        if(employeeId.HasValue) query=query.Where(a=>a.EmployeeId==employeeId.Value);
        if(departmentId.HasValue) query=query.Where(a=>a.Employee.DepartmentId==departmentId.Value);
        if(branchId.HasValue) query=query.Where(a=>a.Employee.Department.BranchId==branchId.Value);
        var schedule=await query.Select(a=>new {
            a.AssignmentId,a.EffectiveFrom,a.EffectiveTo,a.EmployeeId,a.Employee.User.FullName,
            a.Employee.HiredOn,a.Employee.DepartmentId,Department=a.Employee.Department.Name,
            a.Employee.Department.BranchId,Branch=a.Employee.Department.Branch.Name,
            a.Shift.StartTime,a.Shift.EndTime,
            Active=a.Shift.IsActive && a.Employee.Status=="Active" &&
                a.Employee.Department.Branch.IsActive && a.Employee.User.Status=="Active"
        }).ToListAsync(ct);
        // A shift can finish the day after its local start date.
        var lower=start.AddDays(-1);
        var upper=end.AddDays(2);
        var punches=await db.Attendances.AsNoTracking()
            .Where(x=>query.Any(a=>a.AssignmentId==x.ShiftAssignmentId) &&
                x.CheckInAt>=lower && x.CheckInAt<upper)
            .OrderBy(x=>x.CheckInAt).Select(x=>new{x.ShiftAssignmentId,x.CheckInAt,x.CheckOutAt,x.Status})
            .ToListAsync(ct);
        var leaves=(await db.LeaveRequests.AsNoTracking().Where(l=>l.Status=="Approved" &&
            query.Any(a=>a.EmployeeId==l.EmployeeId) && l.StartDate<end && l.EndDate>=start)
            .Select(l=>new{l.EmployeeId,l.StartDate,l.EndDate}).ToListAsync(ct)).ToLookup(l=>l.EmployeeId);
        var byAssignment=punches.ToLookup(p=>p.ShiftAssignmentId);
        var rows=new List<Entry>();
        foreach(var s in schedule)
        {
            var night=s.StartTime>s.EndTime;
            var records=byAssignment[s.AssignmentId].ToLookup(p=>{
                var time=Local(p.CheckInAt);
                return night && time.TimeOfDay<=s.EndTime ? time.Date.AddDays(-1) : time.Date;
            });
            for(var day=start;day<end && day<=now.Date;day=day.AddDays(1))
            {
                if(day<s.HiredOn.Date || day<s.EffectiveFrom.Date ||
                    (s.EffectiveTo.HasValue && day>s.EffectiveTo.Value.Date)) continue;
                var first=records[day].FirstOrDefault();
                var finish=day.Add(s.EndTime).AddDays(night?1:0);
                string status;
                int worked=0, overtime=0;
                if(first!=null)
                {
                    status=first.Status;
                    if(first.CheckOutAt.HasValue)
                    {
                        worked=Math.Max(0,(int)(first.CheckOutAt.Value-first.CheckInAt).TotalMinutes);
                        var begin=day.Add(s.StartTime);
                        var duration=Egypt.IsInvalidTime(begin)||Egypt.IsInvalidTime(finish)
                            ? finish-begin : Utc(finish)-Utc(begin);
                        overtime=Math.Max(0,worked-(int)duration.TotalMinutes);
                    }
                }
                else
                {
                    if(!s.Active || now<=finish || (company.WorkingDaysMask & (1<<(int)day.DayOfWeek))==0) continue;
                    status=leaves[s.EmployeeId].Any(l=>l.StartDate.Date<=day && l.EndDate.Date>=day)
                        ? "Approved Leave" : "Absent";
                }
                rows.Add(new Entry(s.EmployeeId,s.FullName,s.DepartmentId,s.Department,s.BranchId,s.Branch,
                    s.AssignmentId,DateOnly.FromDateTime(day),status,
                    first==null?null:DateTime.SpecifyKind(first.CheckInAt,DateTimeKind.Utc),
                    first?.CheckOutAt is DateTime ch?DateTime.SpecifyKind(ch,DateTimeKind.Utc):null,worked,overtime));
            }
        }
        rows=rows.OrderBy(x=>x.Date).ThenBy(x=>x.EmployeeId).ThenBy(x=>x.AssignmentId).ToList();
        if(Request.Path.Value!.TrimEnd('/').EndsWith("/export",StringComparison.OrdinalIgnoreCase))
            return File(Csv(rows),"text/csv; charset=utf-8",$"attendance-{from:yyyyMMdd}-{to:yyyyMMdd}.csv");
        return Ok(new {from,to,summary=Totals(rows),
            employees=rows.GroupBy(x=>x.EmployeeId).Select(g=>new {employeeId=g.Key,name=g.First().Employee,summary=Totals(g)}),
            departments=rows.GroupBy(x=>x.DepartmentId).Select(g=>new {departmentId=g.Key,name=g.First().Department,summary=Totals(g)}),
            branches=rows.GroupBy(x=>x.BranchId).Select(g=>new {branchId=g.Key,name=g.First().Branch,summary=Totals(g)}),
            rows});
    }

    private static byte[] Csv(IEnumerable<Entry> rows)
    {
        static string Quote(string value)
        {
            var clean=value.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
            if(clean.TrimStart().Length>0 && "=+-@".Contains(clean.TrimStart()[0])) clean="'"+clean;
            return "\"" + clean.Replace("\"","\"\"") + "\"";
        }
        var csv=new StringBuilder("\uFEFFDate,EmployeeId,Employee,DepartmentId,Department,BranchId,Branch,AssignmentId,Status,CheckInUtc,CheckOutUtc,WorkedMinutes,OvertimeMinutes\r\n");
        foreach(var r in rows)
            csv.Append(FormattableString.Invariant($"{r.Date:yyyy-MM-dd},{r.EmployeeId},{Quote(r.Employee)},{r.DepartmentId},{Quote(r.Department)},{r.BranchId},{Quote(r.Branch)},{r.AssignmentId},{Quote(r.Status)},{r.CheckInUtc:O},{r.CheckOutUtc:O},{r.WorkedMinutes},{r.OvertimeMinutes}\r\n"));
        return Encoding.UTF8.GetBytes(csv.ToString());
    }
}
