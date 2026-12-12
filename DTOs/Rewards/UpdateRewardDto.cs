
namespace ShiftIQ.API.DTOs.Rewards
{
    public class UpdateRewardDto
    {
        public string Name { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public int PointsRequired { get; set; }

        public bool IsActive { get; set; }
    }
}
