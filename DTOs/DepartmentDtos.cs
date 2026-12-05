
namespace ShiftIQ.API.DTOs
{
    // Data returned when displaying a department
    public class DepartmentResponseDto
    {
        public int DepartmentId { get; set; }
        public int BranchId { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    // Data required to create a department
    public class CreateDepartmentDto
    {
        public int BranchId { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    // Data required to update a department
    public class UpdateDepartmentDto
    {
        public string Name { get; set; } = string.Empty;
    }
}
