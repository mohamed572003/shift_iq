namespace ShiftIQ.API.DTOs.AttendanceCorrections
{
    public class CreateAttendanceCorrectionDto
    {
        public int EmployeeId { get; set; }

        public int AttendanceId { get; set; }

        public DateTimeOffset? RequestedCheckIn { get; set; }

        public DateTimeOffset? RequestedCheckOut { get; set; }

        public string Reason { get; set; } = string.Empty;
    }
}