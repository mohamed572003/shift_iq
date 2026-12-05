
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

        // Get all employees
        public async Task<List<EmployeeResponseDto>> GetAllAsync()
        {
            return await _context.Employees
                .Select(e => new EmployeeResponseDto
                {
                    EmployeeId = e.EmployeeId,
                    DepartmentId = e.DepartmentId,
                    UserId = e.UserId,
                    EmployeeNumber = e.EmployeeNumber,
                    JobTitle = e.JobTitle,
                    Status = e.Status,
                    HiredOn = e.HiredOn
                })
                .ToListAsync();
        }

        // Get employee by ID
        public async Task<EmployeeResponseDto?> GetByIdAsync(int id)
        {
            return await _context.Employees
                .Where(e => e.EmployeeId == id)
                .Select(e => new EmployeeResponseDto
                {
                    EmployeeId = e.EmployeeId,
                    DepartmentId = e.DepartmentId,
                    UserId = e.UserId,
                    EmployeeNumber = e.EmployeeNumber,
                    JobTitle = e.JobTitle,
                    Status = e.Status,
                    HiredOn = e.HiredOn
                })
                .FirstOrDefaultAsync();
        }

        // Create employee
        public async Task<EmployeeResponseDto> CreateAsync(CreateEmployeeDto dto)
        {
            var employee = new Employee
            {
                DepartmentId = dto.DepartmentId,
                UserId = dto.UserId,
                EmployeeNumber = dto.EmployeeNumber,
                JobTitle = dto.JobTitle,
                Status = dto.Status,
                HiredOn = dto.HiredOn
            };

            _context.Employees.Add(employee);
            await _context.SaveChangesAsync();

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

        // Update employee
        public async Task<bool> UpdateAsync(int id, UpdateEmployeeDto dto)
        {
            var employee = await _context.Employees
                .FirstOrDefaultAsync(e => e.EmployeeId == id);

            if (employee == null)
                return false;

            employee.DepartmentId = dto.DepartmentId;
            employee.EmployeeNumber = dto.EmployeeNumber;
            employee.JobTitle = dto.JobTitle;
            employee.Status = dto.Status;
            employee.HiredOn = dto.HiredOn;

            await _context.SaveChangesAsync();

            return true;
        }

        // Delete employee
        public async Task<bool> DeleteAsync(int id)
        {
            var employee = await _context.Employees
                .FirstOrDefaultAsync(e => e.EmployeeId == id);

            if (employee == null)
                return false;

            _context.Employees.Remove(employee);
            await _context.SaveChangesAsync();

            return true;
        }
    }
}
