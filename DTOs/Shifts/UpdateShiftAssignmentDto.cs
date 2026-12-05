namespace ShiftIQ.API.DTOs.Shifts
{
    public class UpdateShiftAssignmentDto
    {
        public DateTime EffectiveFrom { get; set; }

        public DateTime? EffectiveTo { get; set; }
    }
}