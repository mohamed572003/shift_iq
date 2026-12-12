
namespace ShiftIQ.API.DTOs.Rewards
{
    public class CreateRewardDto
    {
        public int CompanyId { get; set; }

        public string Name { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public int PointsRequired { get; set; }
    }
}
