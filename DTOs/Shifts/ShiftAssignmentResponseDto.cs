namespace ShiftIQ.API.DTOs.Shifts
{
    public class ShiftAssignmentResponseDto
    {
        public int AssignmentId { get; set; }
        public int EmployeeId { get; set; }
        public int ShiftId { get; set; }
        public DateTime EffectiveFrom { get; set; }
        public DateTime? EffectiveTo { get; set; }
    }
}