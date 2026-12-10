
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ShiftIQ.API.Data;

namespace ShiftIQ.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Roles = "Admin,CompanyAdmin,HR")]
    public class UsersController : ControllerBase
    {
        private readonly AppDbContext _context;

        public UsersController(AppDbContext context)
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

        private IQueryable<Models.User> AccessibleUsers()
        {
            var query = _context.Users.AsQueryable();

            if (User.IsInRole("Admin"))
                return query;

            query = query.Where(u =>
                u.CompanyId == CurrentCompanyId &&
                u.Role.Name != "Admin");

            if (User.IsInRole("HR"))
                query = query.Where(u => u.Role.Name == "Employee");

            return query;
        }

        private bool CanManageRole(string role)
        {
            if (User.IsInRole("Admin"))
                return role == "CompanyAdmin";

            if (User.IsInRole("CompanyAdmin"))
                return role == "HR" ||
                       role == "Manager" ||
                       role == "Employee";

            return User.IsInRole("HR") && role == "Employee";
        }

        private async Task<Models.User?> FindManageableUser(int id)
        {
            var user = await AccessibleUsers()
                .Include(u => u.Role)
                .FirstOrDefaultAsync(u => u.UserId == id);

            return user != null && CanManageRole(user.Role.Name)
                ? user : null;
        }

        // GET: api/users
        [HttpGet]
        public async Task<IActionResult> GetUsers()
        {
            var users = await AccessibleUsers()
                .AsNoTracking()
                .Select(u => new
                {
                    u.UserId,
                    u.FullName,
                    u.Email,
                    u.CompanyId,
                    u.RoleId,
                    RoleName = u.Role.Name,
                    u.Status
                }).ToListAsync();

            return Ok(users);
        }

        // GET: api/users/{id}
        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetUser(int id)
        {
            var user = await AccessibleUsers()
                .AsNoTracking()
                .Where(u => u.UserId == id)
                .Select(u => new
                {
                    u.UserId,
                    u.FullName,
                    u.Email,
                    u.CompanyId,
                    u.RoleId,
                    RoleName = u.Role.Name,
                    u.Status
                }).FirstOrDefaultAsync();

            return user == null ? NotFound() : Ok(user);
        }

        // POST: api/users
        [HttpPost]
        public async Task<IActionResult> CreateUser(
            CreateUserRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.FullName) ||
                string.IsNullOrWhiteSpace(request.Password) ||
                System.Text.Encoding.UTF8.GetByteCount(
                    request.Password) > 72)
                return BadRequest("Invalid user data.");

            int companyId = User.IsInRole("Admin")
                ? request.CompanyId : CurrentCompanyId;

            var role = await _context.Roles
                .FindAsync(request.RoleId);

            if (role == null)
                return BadRequest("Invalid role.");

            if (!CanManageRole(role.Name))
                return Forbid();

            if (!await _context.Companies
                .AnyAsync(c => c.CompanyId == companyId))
                return BadRequest("Company not found.");

            var email = request.Email.Trim().ToLowerInvariant();

            if (await _context.Users
                .AnyAsync(u => u.Email.ToLower() == email))
                return Conflict("Email already exists.");

            var user = new Models.User
            {
                FullName = request.FullName.Trim(),
                Email = email,
                CompanyId = companyId,
                RoleId = request.RoleId,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(
                    request.Password),
                Status = "Active"
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            return CreatedAtAction(nameof(GetUser),
                new { id = user.UserId },
                new
                {
                    user.UserId,
                    user.FullName,
                    user.Email,
                    user.CompanyId,
                    user.RoleId,
                    RoleName = role.Name,
                    user.Status
                });
        }

        // PUT: api/users/{id}
        [HttpPut("{id:int}")]
        public async Task<IActionResult> UpdateUser(
            int id, UpdateUserRequest request)
        {
            var user = await FindManageableUser(id);

            if (user == null)
                return NotFound();

            if (string.IsNullOrWhiteSpace(request.FullName))
                return BadRequest("Full name is required.");

            var email = request.Email.Trim().ToLowerInvariant();

            if (await _context.Users.AnyAsync(u =>
                u.Email.ToLower() == email && u.UserId != id))
                return Conflict("Email already exists.");

            user.FullName = request.FullName.Trim();
            user.Email = email;

            await _context.SaveChangesAsync();

            return NoContent();
        }

        // PATCH: api/users/{id}/role
        [HttpPatch("{id:int}/role")]
        [Authorize(Roles = "Admin,CompanyAdmin")]
        public async Task<IActionResult> UpdateRole(
            int id, UpdateRoleRequest request)
        {
            if (id == CurrentUserId)
                return BadRequest("Cannot change your own role.");

            var user = await FindManageableUser(id);

            if (user == null)
                return NotFound();

            var role = await _context.Roles
                .FindAsync(request.RoleId);

            if (role == null)
                return BadRequest("Invalid role.");

            if (!CanManageRole(role.Name))
                return Forbid();

            if (role.Name != "CompanyAdmin" &&
                await _context.Companies.AnyAsync(c =>
                    c.OwnerUserId == id))
            {
                return BadRequest(
                    "Assign another company owner first.");
            }

            user.RoleId = request.RoleId;

            await _context.SaveChangesAsync();

            return NoContent();
        }

        // PATCH: api/users/{id}/status
        [HttpPatch("{id:int}/status")]
        public async Task<IActionResult> UpdateStatus(
            int id, UpdateStatusRequest request)
        {
            if (id == CurrentUserId)
                return BadRequest("Cannot change your own status.");

            var user = await FindManageableUser(id);

            if (user == null)
                return NotFound();

            if (request.Status != "Active" &&
                request.Status != "Inactive")
                return BadRequest(
                    "Status must be Active or Inactive.");

            if (request.Status == "Inactive" &&
                await _context.Companies.AnyAsync(c =>
                    c.OwnerUserId == id))
            {
                return BadRequest(
                    "Assign another company owner first.");
            }

            user.Status = request.Status;

            await _context.SaveChangesAsync();

            return NoContent();
        }
    }

    public class UpdateUserRequest
    {
        [Required, MaxLength(200)]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress, MaxLength(320)]
        public string Email { get; set; } = string.Empty;
    }

    public class CreateUserRequest : UpdateUserRequest
    {
        [Required, MinLength(8)]
        public string Password { get; set; } = string.Empty;

        public int CompanyId { get; set; }

        [Range(1, int.MaxValue)]
        public int RoleId { get; set; }
    }

    public class UpdateRoleRequest
    {
        [Range(1, int.MaxValue)]
        public int RoleId { get; set; }
    }

    public class UpdateStatusRequest
    {
        [Required]
        public string Status { get; set; } = string.Empty;
    }
}

