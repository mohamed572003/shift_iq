using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.Models;
using ShiftIQ.API.DTOs.Shifts;

namespace ShiftIQ.API.Controllers;

// Existing shift actions take companyId from a query parameter or creation DTO.
// Match it to the authenticated tenant before those services run.
public sealed class ShiftScopeFilter(AppDbContext db) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        if (ctx.Controller is not ShiftsController && ctx.Controller is not ShiftAssignmentsController)
        {
            await next();
            return;
        }
        var user = ctx.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true) { ctx.Result = new UnauthorizedResult(); return; }
        if (!user.IsInRole("CompanyAdmin") && !user.IsInRole("HR"))
        { ctx.Result = new ForbidResult(); return; }
        var company = ctx.ActionArguments.Values.OfType<CreateShiftDto>().FirstOrDefault()?.CompanyId
            ?? (ctx.ActionArguments.TryGetValue("companyId", out var raw) && raw is int value ? value : 0);
        if (!int.TryParse(user.FindFirst("companyId")?.Value, out int id) || company != id || id < 1)
        { ctx.Result = new NotFoundResult(); return; }

        var assignment = ctx.ActionArguments.Values.OfType<CreateShiftAssignmentDto>().FirstOrDefault();
        if (assignment == null) { await next(); return; }
        if (assignment.EffectiveFrom == default)
        { ctx.Result = new BadRequestObjectResult("EffectiveFrom is required."); return; }
        // Serialize assignment creation for this employee, including the overlap check.
        await using var tx = await db.Database.BeginTransactionAsync();
        var lockKey = $"shift-assignment-{id}-{assignment.EmployeeId}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DECLARE @rc int; EXEC @rc = sp_getapplock @Resource={lockKey}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @rc < 0 THROW 50001, 'Assignment busy', 1;");
        if (!await db.Employees.AnyAsync(e => e.EmployeeId == assignment.EmployeeId &&
            e.User.CompanyId == id && e.Department.Branch.CompanyId == id &&
            e.Department.Branch.IsActive && e.Status == "Active"))
        { ctx.Result = new NotFoundResult(); return; }
        var result = await next();
        if (result.Exception == null && result.Result is CreatedAtActionResult)
            await tx.CommitAsync();
    }
}

[ApiController, Authorize(Roles = "CompanyAdmin,HR"), Route("api")]
public sealed class OrganizationController(AppDbContext db) : ControllerBase
{
    private int Tenant => int.Parse(User.FindFirst("companyId")!.Value);
    private IQueryable<Branch> Branches => db.Branches.Where(b => b.CompanyId == Tenant);
    private IQueryable<Department> Departments => db.Departments.Where(d => d.Branch.CompanyId == Tenant);
    private static object ViewBranch(Branch b) => new { b.BranchId, b.CompanyId, b.Name, b.Latitude,
        b.Longitude, b.GeofenceRadiusMeters, b.IsActive };
    private static object ViewDepartment(Department d) => new { d.DepartmentId, d.BranchId, d.Name };

    [HttpGet("branches")]
    public async Task<IActionResult> ListBranches() =>
        Ok((await Branches.AsNoTracking().OrderBy(b=>b.Name).ToListAsync()).Select(ViewBranch));

    [HttpGet("branches/{id:int}")]
    public async Task<IActionResult> GetBranch(int id) =>
        await Branches.AsNoTracking().FirstOrDefaultAsync(b=>b.BranchId==id) is Branch b
            ? Ok(ViewBranch(b)) : NotFound();

    [HttpPost("branches")]
    public async Task<IActionResult> CreateBranch(BranchInput input)
    {
        if (input.CompanyId.HasValue && input.CompanyId != Tenant) return NotFound();
        if (await Branches.AnyAsync(b=>b.Name==input.Name.Trim())) return Conflict("Branch name in use.");
        var b = new Branch { CompanyId=Tenant, IsActive=true };
        SetBranch(b,input);
        db.Branches.Add(b);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(GetBranch), new {id=b.BranchId}, ViewBranch(b));
    }

    private static void SetBranch(Branch b, BranchInput input)
    {
        b.Name=input.Name.Trim();
        b.Latitude=input.Latitude;
        b.Longitude=input.Longitude;
        b.GeofenceRadiusMeters=input.GeofenceRadiusMeters;
        b.IsActive=input.IsActive ?? b.IsActive;
    }

    [HttpPut("branches/{id:int}")]
    public async Task<IActionResult> UpdateBranch(int id, BranchInput input)
    {
        var b=await Branches.FirstOrDefaultAsync(x=>x.BranchId==id);
        if (b==null || (input.CompanyId.HasValue && input.CompanyId!=Tenant)) return NotFound();
        if (await Branches.AnyAsync(x=>x.BranchId!=id && x.Name==input.Name.Trim())) return Conflict("Branch name in use.");
        SetBranch(b,input);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("branches/{id:int}")]
    public async Task<IActionResult> DeactivateBranch(int id)
    {
        var b=await Branches.FirstOrDefaultAsync(x=>x.BranchId==id);
        if (b==null) return NotFound();
        b.IsActive=false;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("departments")]
    public async Task<IActionResult> ListDepartments(int? branchId) =>
        Ok((await Departments.AsNoTracking().Where(d=>branchId==null || d.BranchId==branchId)
            .OrderBy(d=>d.Name).ToListAsync()).Select(ViewDepartment));

    [HttpGet("departments/{id:int}")]
    public async Task<IActionResult> GetDepartment(int id) =>
        await Departments.AsNoTracking().FirstOrDefaultAsync(d=>d.DepartmentId==id) is Department d
            ? Ok(ViewDepartment(d)) : NotFound();

    [HttpPost("departments")]
    public async Task<IActionResult> CreateDepartment(DepartmentInput input)
    {
        if (input.BranchId is not > 0) return BadRequest("BranchId is required.");
        if (!await Branches.AnyAsync(b=>b.BranchId==input.BranchId && b.IsActive)) return NotFound();
        if (await Departments.AnyAsync(d=>d.BranchId==input.BranchId && d.Name==input.Name.Trim()))
            return Conflict("Department name in use.");
        var d=new Department { BranchId=input.BranchId.Value,Name=input.Name.Trim() };
        db.Departments.Add(d);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(GetDepartment),new {id=d.DepartmentId},ViewDepartment(d));
    }

    [HttpPut("departments/{id:int}")]
    public async Task<IActionResult> RenameDepartment(int id, DepartmentInput input)
    {
        var d=await Departments.FirstOrDefaultAsync(x=>x.DepartmentId==id);
        if (d==null) return NotFound();
        if (input.BranchId.HasValue && input.BranchId!=d.BranchId) return BadRequest("Cannot move department.");
        if (await Departments.AnyAsync(x=>x.BranchId==d.BranchId && x.DepartmentId!=id && x.Name==input.Name.Trim()))
            return Conflict("Department name in use.");
        d.Name=input.Name.Trim();
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("departments/{id:int}")]
    public async Task<IActionResult> DeleteDepartment(int id)
    {
        var d=await Departments.FirstOrDefaultAsync(x=>x.DepartmentId==id);
        if (d==null) return NotFound();
        if (await db.Employees.AnyAsync(e=>e.DepartmentId==id)) return Conflict("Department has employees.");
        db.Departments.Remove(d);
        try { await db.SaveChangesAsync(); }
        catch(DbUpdateException) { return Conflict("Department still referenced."); }
        return NoContent();
    }
}

public sealed record BranchInput([Required,MaxLength(100)] string Name,
    [Range(-90,90)] decimal Latitude, [Range(-180,180)] decimal Longitude,
    [Range(1,10000)] decimal GeofenceRadiusMeters, int? CompanyId=null, bool? IsActive=null);
public sealed record DepartmentInput([Required,MaxLength(100)] string Name, int? BranchId=null);
