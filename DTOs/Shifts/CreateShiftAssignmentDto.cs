
namespace ShiftIQ.API.DTOs.Shifts
{
    public class CreateShiftAssignmentDto
    {
        public int EmployeeId { get; set; }

        public int ShiftId { get; set; }

        public DateTime EffectiveFrom { get; set; }

        public DateTime? EffectiveTo { get; set; }
    }
}
