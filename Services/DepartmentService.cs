
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Services
{
    public class DepartmentService
    {
        private readonly AppDbContext _context;

        public DepartmentService(AppDbContext context)
        {
            _context = context;
        }

        // Get all departments
        public async Task<List<DepartmentResponseDto>> GetAllAsync()
        {
            return await _context.Departments
                .Select(d => new DepartmentResponseDto
                {
                    DepartmentId = d.DepartmentId,
                    BranchId = d.BranchId,
                    Name = d.Name
                })
                .ToListAsync();
        }

        // Get department by ID
        public async Task<DepartmentResponseDto?> GetByIdAsync(int id)
        {
            return await _context.Departments
                .Where(d => d.DepartmentId == id)
                .Select(d => new DepartmentResponseDto
                {
                    DepartmentId = d.DepartmentId,
                    BranchId = d.BranchId,
                    Name = d.Name
                })
                .FirstOrDefaultAsync();
        }

        // Create department
        public async Task<DepartmentResponseDto> CreateAsync(CreateDepartmentDto dto)
        {
            var department = new Department
            {
                BranchId = dto.BranchId,
                Name = dto.Name
            };

            _context.Departments.Add(department);
            await _context.SaveChangesAsync();

            return new DepartmentResponseDto
            {
                DepartmentId = department.DepartmentId,
                BranchId = department.BranchId,
                Name = department.Name
            };
        }

        // Update department
        public async Task<bool> UpdateAsync(int id, UpdateDepartmentDto dto)
        {
            var department = await _context.Departments
                .FirstOrDefaultAsync(d => d.DepartmentId == id);

            if (department == null)
                return false;

            department.Name = dto.Name;

            await _context.SaveChangesAsync();

            return true;
        }

        // Delete department
        public async Task<bool> DeleteAsync(int id)
        {
            var department = await _context.Departments
                .FirstOrDefaultAsync(d => d.DepartmentId == id);

            if (department == null)
                return false;

            _context.Departments.Remove(department);
            await _context.SaveChangesAsync();

            return true;
        }
    }
}
