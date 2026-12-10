
using Microsoft.EntityFrameworkCore;
using ShiftIQ.API.Data;
using ShiftIQ.API.DTOs.Shifts;
using ShiftIQ.API.Models;

namespace ShiftIQ.API.Services
{
    public class ShiftService
    {
        private readonly AppDbContext _db;

        public ShiftService(AppDbContext db)
        {
            _db = db;
        }

        // Get all shifts for a company
        public async Task<List<Shift>> GetAllShiftsAsync(int companyId)
        {
            return await _db.Shifts
                .Where(s => s.CompanyId == companyId)
                .ToListAsync();
        }

        // Get shift by ID
        public async Task<Shift?> GetShiftByIdAsync(int shiftId, int companyId)
        {
            return await _db.Shifts
                .FirstOrDefaultAsync(s =>
                    s.ShiftId == shiftId &&
                    s.CompanyId == companyId);
        }

        // Create new shift
        public async Task<Shift> CreateShiftAsync(CreateShiftDto dto)
        {
            bool companyExists = await _db.Companies
                .AnyAsync(c => c.CompanyId == dto.CompanyId);

            if (!companyExists)
                throw new KeyNotFoundException("Company not found.");

            if (dto.StartTime == dto.EndTime)
                throw new ArgumentException("Shift start and end times cannot be equal.");

            if (dto.GracePeriodMinutes < 0)
                throw new ArgumentException("Grace period cannot be negative.");

            var shift = new Shift
            {
                CompanyId = dto.CompanyId,
                Name = dto.Name,
                StartTime = dto.StartTime,
                EndTime = dto.EndTime,
                GracePeriodMinutes = dto.GracePeriodMinutes,
                IsActive = true
            };

            _db.Shifts.Add(shift);
            await _db.SaveChangesAsync();

            return shift;
        }

        // Update existing shift
        public async Task<Shift> UpdateShiftAsync(
            int shiftId,
            int companyId,
            UpdateShiftDto dto)
        {
            var shift = await _db.Shifts.FirstOrDefaultAsync(s =>
                s.ShiftId == shiftId &&
                s.CompanyId == companyId);

            if (shift == null)
                throw new KeyNotFoundException("Shift not found.");

            if (dto.StartTime == dto.EndTime)
                throw new ArgumentException("Shift start and end times cannot be equal.");

            if (dto.GracePeriodMinutes < 0)
                throw new ArgumentException("Grace period cannot be negative.");

            shift.Name = dto.Name;
            shift.StartTime = dto.StartTime;
            shift.EndTime = dto.EndTime;
            shift.GracePeriodMinutes = dto.GracePeriodMinutes;

            // Update IsActive only when explicitly provided
            if (dto.IsActive.HasValue)
            {
                shift.IsActive = dto.IsActive.Value;
            }

            await _db.SaveChangesAsync();

            return shift;
        }

        // Deactivate shift (Soft Delete)
        public async Task<bool> DeactivateShiftAsync(int shiftId, int companyId)
        {
            var shift = await _db.Shifts.FirstOrDefaultAsync(s =>
                s.ShiftId == shiftId &&
                s.CompanyId == companyId);

            if (shift == null)
                throw new KeyNotFoundException("Shift not found.");

            shift.IsActive = false;

            await _db.SaveChangesAsync();

            return true;
        }
    }
}
