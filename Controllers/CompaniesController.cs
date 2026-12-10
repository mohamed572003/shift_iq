using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using ShiftIQ.API.Data;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/companies")]
    [Authorize(Roles = "Admin,CompanyAdmin")]
    public class CompaniesController : ControllerBase
    {
        private readonly AppDbContext _context;

        public CompaniesController(AppDbContext context)
        {
            _context = context;
        }

        private int CurrentCompanyId =>
            int.TryParse(User.FindFirst("companyId")?.Value,
                out int id) ? id : -1;

        private int CurrentUserId =>
            int.TryParse(
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? User.FindFirst("sub")?.Value,
                out int id) ? id : -1;


        private static int[] DecodeWorkingDays(int mask)
        {
            return Enumerable.Range(0, 7)
                .Where(day => (mask & (1 << day)) != 0)
                .ToArray();
        }

        private IQueryable<Company> AccessibleCompanies()
        {
            var query = _context.Companies.AsQueryable();

            if (User.IsInRole("Admin"))
                return query;

            return query.Where(c =>
                c.CompanyId == CurrentCompanyId);
        }

        // GET: api/companies
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var companies = await AccessibleCompanies()
                .AsNoTracking()
                .Select(c => new
                {
                    c.CompanyId,
                    c.Name,
                    c.Status,
                    c.CreatedAt,
                    c.OwnerUserId,
                    c.GracePeriodMinutes,
                    c.GeofenceRadiusMeters,
                    c.MaxGpsAccuracyMeters,
                    WorkingDays = DecodeWorkingDays(c.WorkingDaysMask)
                })
                .ToListAsync();

            return Ok(companies);
        }

        // GET: api/companies/1
        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var company = await AccessibleCompanies()
                .AsNoTracking()
                .Where(c => c.CompanyId == id)
                .Select(c => new
                {
                    c.CompanyId,
                    c.Name,
                    c.Status,
                    c.CreatedAt,
                    c.OwnerUserId,
                    c.GracePeriodMinutes,
                    c.GeofenceRadiusMeters,
                    c.MaxGpsAccuracyMeters,
                    WorkingDays = DecodeWorkingDays(c.WorkingDaysMask)
                })
                .FirstOrDefaultAsync();

            return company == null
                ? NotFound()
                : Ok(company);
        }

        // POST: api/companies
        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Create(
            CreateCompanyRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Name) ||
                string.IsNullOrWhiteSpace(request.OwnerFullName) ||
                string.IsNullOrWhiteSpace(request.OwnerPassword) ||
                System.Text.Encoding.UTF8.GetByteCount(
                    request.OwnerPassword) > 72)
            {
                return BadRequest("Invalid company or owner data.");
            }

            var name = request.Name.Trim();
            var email = request.OwnerEmail.Trim().ToLowerInvariant();

            if (await _context.Companies.AnyAsync(c =>
                c.Name.ToLower() == name.ToLower()))
            {
                return Conflict("Company already exists.");
            }

            if (await _context.Users.AnyAsync(u =>
                u.Email.ToLower() == email))
            {
                return Conflict("Owner email already exists.");
            }

            var ownerRole = await _context.Roles
                .FirstOrDefaultAsync(r => r.Name == "CompanyAdmin");

            if (ownerRole == null)
                return BadRequest("CompanyAdmin role is missing.");

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            var company = new Company
            {
                Name = name,
                Status = "Active",
                CreatedAt = DateTime.UtcNow,
                GracePeriodMinutes = 15,
                GeofenceRadiusMeters = 100,
                MaxGpsAccuracyMeters = 100
            };

            _context.Companies.Add(company);
            await _context.SaveChangesAsync();

            var owner = new Models.User
            {
                FullName = request.OwnerFullName.Trim(),
                Email = email,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(
                    request.OwnerPassword),
                CompanyId = company.CompanyId,
                RoleId = ownerRole.RoleId,
                Status = "Active"
            };

            _context.Users.Add(owner);
            await _context.SaveChangesAsync();

            company.OwnerUserId = owner.UserId;

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = CurrentUserId,
                Action = "CreateCompany",
                EntityType = "Company",
                EntityId = company.CompanyId.ToString(),
                Details = JsonSerializer.Serialize(new
                {
                    company.Name,
                    company.OwnerUserId
                }),
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return CreatedAtAction(
                nameof(GetById),
                new { id = company.CompanyId },
                new
                {
                    company.CompanyId,
                    company.Name,
                    company.Status,
                    company.OwnerUserId,
                    company.GracePeriodMinutes,
                    company.GeofenceRadiusMeters,
                    company.MaxGpsAccuracyMeters,
                    WorkingDays = Enumerable.Range(0, 7)
                        .Where(day => (company.WorkingDaysMask & (1 << day)) != 0)
                        .ToArray()
                });
        }

        // PUT: api/companies/1
        [HttpPut("{id:int}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Update(
            int id, UpdateCompanyRequest request)
        {
            var company = await _context.Companies.FindAsync(id);

            if (company == null)
                return NotFound();

            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest("Company name is required.");

            var name = request.Name.Trim();

            if (await _context.Companies.AnyAsync(c =>
                c.CompanyId != id &&
                c.Name.ToLower() == name.ToLower()))
            {
                return Conflict("Company name already exists.");
            }

            var oldName = company.Name;
            company.Name = name;

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = CurrentUserId,
                Action = "UpdateCompany",
                EntityType = "Company",
                EntityId = id.ToString(),
                Details = JsonSerializer.Serialize(new
                {
                    OldName = oldName,
                    NewName = company.Name
                }),
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            return NoContent();
        }

        // PATCH: api/companies/1/status
        [HttpPatch("{id:int}/status")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateStatus(
            int id, UpdateCompanyStatusRequest request)
        {
            var company = await _context.Companies.FindAsync(id);

            if (company == null)
                return NotFound();

            if (request.Status != "Active" &&
                request.Status != "Suspended")
            {
                return BadRequest(
                    "Status must be Active or Suspended.");
            }

            var oldStatus = company.Status;
            company.Status = request.Status;

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = CurrentUserId,
                Action = "UpdateCompanyStatus",
                EntityType = "Company",
                EntityId = id.ToString(),
                Details = JsonSerializer.Serialize(new
                {
                    OldStatus = oldStatus,
                    NewStatus = company.Status
                }),
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            return NoContent();
        }

        // PATCH: api/companies/1/owner
        [HttpPatch("{id:int}/owner")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AssignOwner(
            int id, AssignCompanyOwnerRequest request)
        {
            var company = await _context.Companies.FindAsync(id);

            if (company == null)
                return NotFound();

            var owner = await _context.Users
                .Include(u => u.Role)
                .FirstOrDefaultAsync(u =>
                    u.UserId == request.OwnerUserId &&
                    u.CompanyId == id);

            if (owner == null)
                return BadRequest(
                    "Owner must belong to this company.");

            if (owner.Role.Name != "CompanyAdmin")
                return BadRequest(
                    "Owner must have the CompanyAdmin role.");

            if (owner.Status != "Active")
                return BadRequest(
                    "Owner account must be active.");

            if (await _context.Companies.AnyAsync(c =>
                c.CompanyId != id &&
                c.OwnerUserId == owner.UserId))
            {
                return Conflict(
                    "User already owns another company.");
            }

            var oldOwnerId = company.OwnerUserId;
            company.OwnerUserId = owner.UserId;

            _context.AuditLogs.Add(new AuditLog
            {
                UserId = CurrentUserId,
                Action = "AssignCompanyOwner",
                EntityType = "Company",
                EntityId = id.ToString(),
                Details = JsonSerializer.Serialize(new
                {
                    OldOwnerUserId = oldOwnerId,
                    NewOwnerUserId = owner.UserId
                }),
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            return NoContent();
        }

        // GET: api/companies/1/attendance-rules
        [HttpGet("{id:int}/attendance-rules")]
        public async Task<IActionResult> GetAttendanceRules(int id)
        {
            var rules = await AccessibleCompanies()
                .AsNoTracking()
                .Where(c => c.CompanyId == id)
                .Select(c => new
                {
                    c.CompanyId,
                    c.GracePeriodMinutes,
                    c.GeofenceRadiusMeters,
                    c.MaxGpsAccuracyMeters,
                    WorkingDays = DecodeWorkingDays(c.WorkingDaysMask)
                })
                .FirstOrDefaultAsync();

            return rules == null
                ? NotFound()
                : Ok(rules);
        }

        // PUT: api/companies/1/attendance-rules
        [HttpPut("{id:int}/attendance-rules")]
        public async Task<IActionResult> UpdateAttendanceRules(
            int id, UpdateAttendanceRulesRequest request)
        {
            var company = await AccessibleCompanies()
                .FirstOrDefaultAsync(c => c.CompanyId == id);

            if (company == null)
                return NotFound();

            if (!User.IsInRole("Admin") &&
                company.OwnerUserId != CurrentUserId)
            {
                return Forbid();
            }

            if (request.WorkingDays != null &&
                (request.WorkingDays.Length == 0 ||
                 request.WorkingDays.Any(day => day < 0 || day > 6) ||
                 request.WorkingDays.Distinct().Count() !=
                    request.WorkingDays.Length))
            {
                return BadRequest(
                    "WorkingDays must contain unique values from 0 to 6.");
            }

            var oldRules = new
            {
                company.GracePeriodMinutes,
                company.GeofenceRadiusMeters,
                company.MaxGpsAccuracyMeters,
                    WorkingDays = Enumerable.Range(0, 7)
                        .Where(day => (company.WorkingDaysMask & (1 << day)) != 0)
                        .ToArray()
            };

            company.GracePeriodMinutes =
                request.GracePeriodMinutes;

            company.GeofenceRadiusMeters =
                request.GeofenceRadiusMeters;

            company.MaxGpsAccuracyMeters =
                request.MaxGpsAccuracyMeters;

            if (request.WorkingDays != null)
            {
                company.WorkingDaysMask = request.WorkingDays
                    .Aggregate(0, (mask, day) => mask | (1 << day));
            }


            _context.AuditLogs.Add(new AuditLog
            {
                UserId = CurrentUserId,
                Action = "UpdateAttendanceRules",
                EntityType = "Company",
                EntityId = id.ToString(),
                Details = JsonSerializer.Serialize(new
                {
                    OldRules = oldRules,
                    NewRules = new
                    {
                        company.GracePeriodMinutes,
                        company.GeofenceRadiusMeters,
                        company.MaxGpsAccuracyMeters,
                    WorkingDays = Enumerable.Range(0, 7)
                        .Where(day => (company.WorkingDaysMask & (1 << day)) != 0)
                        .ToArray()
                    }
                }),
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            return NoContent();
        }

        // GET: api/companies/1/audit-logs
        [HttpGet("{id:int}/audit-logs")]
        public async Task<IActionResult> GetAuditLogs(int id)
        {
            var company = await AccessibleCompanies()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.CompanyId == id);

            if (company == null)
                return NotFound();

            if (!User.IsInRole("Admin") &&
                company.OwnerUserId != CurrentUserId)
            {
                return Forbid();
            }

            var entityId = id.ToString();

            var logs = await _context.AuditLogs
                .AsNoTracking()
                .Where(a =>
                    a.EntityType == "Company" &&
                    a.EntityId == entityId)
                .OrderByDescending(a => a.CreatedAt)
                .ThenByDescending(a => a.AuditLogId)
                .Select(a => new
                {
                    a.AuditLogId,
                    a.UserId,
                    UserName = a.User.FullName,
                    a.Action,
                    a.EntityType,
                    a.EntityId,
                    a.Details,
                    a.CreatedAt
                })
                .Take(100)
                .ToListAsync();

            return Ok(logs);
        }
    }

    public class CreateCompanyRequest
    {
        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(200)]
        public string OwnerFullName { get; set; } = string.Empty;

        [Required, EmailAddress, MaxLength(320)]
        public string OwnerEmail { get; set; } = string.Empty;

        [Required, MinLength(8)]
        public string OwnerPassword { get; set; } = string.Empty;
    }

    public class UpdateCompanyRequest
    {
        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;
    }

    public class UpdateCompanyStatusRequest
    {
        [Required]
        public string Status { get; set; } = string.Empty;
    }

    public class AssignCompanyOwnerRequest
    {
        [Range(1, int.MaxValue)]
        public int OwnerUserId { get; set; }
    }

    public class UpdateAttendanceRulesRequest
    {
        public int[]? WorkingDays { get; set; }
        [Range(0, 120)]
        public int GracePeriodMinutes { get; set; } = 15;

        [Range(typeof(decimal), "1", "10000")]
        public decimal GeofenceRadiusMeters { get; set; } = 100;

        [Range(typeof(decimal), "1", "1000")]
        public decimal MaxGpsAccuracyMeters { get; set; } = 100;
    }
}






