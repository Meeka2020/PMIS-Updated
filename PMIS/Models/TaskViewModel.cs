namespace PMIS.Models
{

    public class TaskViewModel
    {
        public int Id { get; set; }

        public string TaskName { get; set; } = string.Empty;

        public string Project { get; set; } = string.Empty;

        public string AssignedTo { get; set; } = string.Empty;

        public DateTime DueDate { get; set; }

        public string Status { get; set; } = string.Empty;

        public string Priority { get; set; } = string.Empty;
    }
}
