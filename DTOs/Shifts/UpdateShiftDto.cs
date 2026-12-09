
namespace ShiftIQ.API.DTOs.Shifts
{
    public class UpdateShiftDto
    {
        public string Name { get; set; } = string.Empty;

        public TimeSpan StartTime { get; set; }

        public TimeSpan EndTime { get; set; }

        public int GracePeriodMinutes { get; set; }

        public bool? IsActive { get; set; }
    }
}
