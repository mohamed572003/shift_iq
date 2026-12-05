
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Services
{
    public class BranchService
    {
        private readonly AppDbContext _context;

        public BranchService(AppDbContext context)
        {
            _context = context;
        }

        // Get all branches
        public async Task<List<BranchResponseDto>> GetAllAsync()
        {
            return await _context.Branches
                .Select(b => new BranchResponseDto
                {
                    BranchId = b.BranchId,
                    CompanyId = b.CompanyId,
                    Name = b.Name,
                    Latitude = b.Latitude,
                    Longitude = b.Longitude,
                    GeofenceRadiusMeters = b.GeofenceRadiusMeters,
                    IsActive = b.IsActive
                })
                .ToListAsync();
        }

        // Get branch by ID
        public async Task<BranchResponseDto?> GetByIdAsync(int id)
        {
            return await _context.Branches
                .Where(b => b.BranchId == id)
                .Select(b => new BranchResponseDto
                {
                    BranchId = b.BranchId,
                    CompanyId = b.CompanyId,
                    Name = b.Name,
                    Latitude = b.Latitude,
                    Longitude = b.Longitude,
                    GeofenceRadiusMeters = b.GeofenceRadiusMeters,
                    IsActive = b.IsActive
                })
                .FirstOrDefaultAsync();
        }

        // Create branch
        public async Task<BranchResponseDto> CreateAsync(CreateBranchDto dto)
        {
            var branch = new Branch
            {
                CompanyId = dto.CompanyId,
                Name = dto.Name,
                Latitude = dto.Latitude,
                Longitude = dto.Longitude,
                GeofenceRadiusMeters = dto.GeofenceRadiusMeters,
                IsActive = true
            };

            _context.Branches.Add(branch);
            await _context.SaveChangesAsync();

            return new BranchResponseDto
            {
                BranchId = branch.BranchId,
                CompanyId = branch.CompanyId,
                Name = branch.Name,
                Latitude = branch.Latitude,
                Longitude = branch.Longitude,
                GeofenceRadiusMeters = branch.GeofenceRadiusMeters,
                IsActive = branch.IsActive
            };
        }

        // Update branch
        public async Task<bool> UpdateAsync(int id, UpdateBranchDto dto)
        {
            var branch = await _context.Branches
                .FirstOrDefaultAsync(b => b.BranchId == id);

            if (branch == null)
                return false;

            branch.Name = dto.Name;
            branch.Latitude = dto.Latitude;
            branch.Longitude = dto.Longitude;
            branch.GeofenceRadiusMeters = dto.GeofenceRadiusMeters;
            branch.IsActive = dto.IsActive;

            await _context.SaveChangesAsync();

            return true;
        }

        // Delete branch
        public async Task<bool> DeleteAsync(int id)
        {
            var branch = await _context.Branches
                .FirstOrDefaultAsync(b => b.BranchId == id);

            if (branch == null)
                return false;

            _context.Branches.Remove(branch);
            await _context.SaveChangesAsync();

            return true;
        }
    }
}
