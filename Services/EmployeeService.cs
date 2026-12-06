
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Services
{
    public class EmployeeService
    {
        private readonly AppDbContext _context;

        public EmployeeService(AppDbContext context)
        {
            _context = context;
        }

        private IQueryable<Employee> AccessibleEmployees(int? companyId)
        {
            var query = _context.Employees.AsQueryable();

            if (companyId.HasValue)
            {
                query = query.Where(e =>
                    e.User.CompanyId == companyId.Value &&
                    e.Department.Branch.CompanyId == companyId.Value);
            }

            return query;
        }

        private static EmployeeResponseDto ToDto(Employee employee)
        {
            return new EmployeeResponseDto
            {
                EmployeeId = employee.EmployeeId,
                DepartmentId = employee.DepartmentId,
                UserId = employee.UserId,
                EmployeeNumber = employee.EmployeeNumber,
                JobTitle = employee.JobTitle,
                Status = employee.Status,
                HiredOn = employee.HiredOn
            };
        }

        public async Task<List<EmployeeResponseDto>> GetAllAsync(
            int? companyId)
        {
            var employees = await AccessibleEmployees(companyId)
                .AsNoTracking()
                .ToListAsync();

            return employees.Select(ToDto).ToList();
        }

        public async Task<EmployeeResponseDto?> GetByIdAsync(
            int id, int? companyId)
        {
            var employee = await AccessibleEmployees(companyId)
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == id);

            return employee == null ? null : ToDto(employee);
        }

        public async Task<EmployeeResponseDto> CreateAsync(
            CreateEmployeeDto dto, int? companyId)
        {
            var user = await _context.Users
                .Include(u => u.Role)
                .FirstOrDefaultAsync(u => u.UserId == dto.UserId);

            if (user == null ||
                (companyId.HasValue &&
                 user.CompanyId != companyId.Value))
            {
                throw new InvalidOperationException(
                    "Invalid user.");
            }

            if (user.Role == null ||
                (user.Role.Name != "Employee" &&
                 user.Role.Name != "Manager" &&
                 user.Role.Name != "HR"))
            {
                throw new InvalidOperationException(
                    "This user role cannot be linked to an employee.");
            }

            var validDepartment = await _context.Departments
                .AnyAsync(d =>
                    d.DepartmentId == dto.DepartmentId &&
                    d.Branch.CompanyId == user.CompanyId);

            if (!validDepartment)
            {
                throw new InvalidOperationException(
                    "Invalid department for this company.");
            }

            if (await _context.Employees.AnyAsync(
                e => e.UserId == dto.UserId))
            {
                throw new InvalidOperationException(
                    "User is already linked to an employee.");
            }

            if (await _context.Employees.AnyAsync(e =>
                e.User.CompanyId == user.CompanyId &&
                e.EmployeeNumber == dto.EmployeeNumber))
            {
                throw new InvalidOperationException(
                    "Employee number already exists.");
            }

            var employee = new Employee
            {
                DepartmentId = dto.DepartmentId,
                UserId = dto.UserId,
                EmployeeNumber = dto.EmployeeNumber.Trim(),
                JobTitle = dto.JobTitle.Trim(),
                Status = dto.Status,
                HiredOn = dto.HiredOn
            };

            _context.Employees.Add(employee);
            await _context.SaveChangesAsync();

            return ToDto(employee);
        }

        public async Task<bool> UpdateAsync(
            int id, UpdateEmployeeDto dto, int? companyId)
        {
            var employee = await AccessibleEmployees(companyId)
                .Include(e => e.User)
                .FirstOrDefaultAsync(e => e.EmployeeId == id);

            if (employee == null)
                return false;

            var validDepartment = await _context.Departments
                .AnyAsync(d =>
                    d.DepartmentId == dto.DepartmentId &&
                    d.Branch.CompanyId == employee.User.CompanyId);

            if (!validDepartment)
            {
                throw new InvalidOperationException(
                    "Invalid department for this company.");
            }

            if (await _context.Employees.AnyAsync(e =>
                e.EmployeeId != id &&
                e.User.CompanyId == employee.User.CompanyId &&
                e.EmployeeNumber == dto.EmployeeNumber))
            {
                throw new InvalidOperationException(
                    "Employee number already exists.");
            }

            employee.DepartmentId = dto.DepartmentId;
            employee.EmployeeNumber = dto.EmployeeNumber.Trim();
            employee.JobTitle = dto.JobTitle.Trim();
            employee.Status = dto.Status;
            employee.HiredOn = dto.HiredOn;

            await _context.SaveChangesAsync();

            return true;
        }

        public async Task<bool> DeleteAsync(int id, int? companyId)
        {
            var employee = await AccessibleEmployees(companyId)
                .FirstOrDefaultAsync(e => e.EmployeeId == id);

            if (employee == null)
                return false;

            // Soft delete to preserve employee history.
            employee.Status = "Inactive";

            await _context.SaveChangesAsync();

            return true;
        }
    }
}
