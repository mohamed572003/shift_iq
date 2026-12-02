
using System.ComponentModel.DataAnnotations;

namespace ShiftIQ.API.DTOs.AttendanceCorrections
{
    public class ReviewAttendanceCorrectionDto
    {
        [Range(1, int.MaxValue)]
        public int ReviewedBy { get; set; }

        public string? DecisionNote { get; set; }
    }
}
