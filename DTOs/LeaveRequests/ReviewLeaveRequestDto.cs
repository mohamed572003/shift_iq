namespace ShiftIQ.API.DTOs.LeaveRequests
{
    public class ReviewLeaveRequestDto
    {
        public int ReviewedBy { get; set; }

        public string? DecisionNote { get; set; }
    }
}