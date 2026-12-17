using System;
using System.ComponentModel.DataAnnotations;

namespace PMIS.Models
{
    public class PMISProject
    {
        public int ProjectID { get; set; }

        [Required]
        public string ProjectCode { get; set; } = string.Empty;

        [Required]
        public string ProjectName { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        [Required]
        public DateTime StartDate { get; set; }

        [Required]
        public DateTime EndDate { get; set; }

        public int ManagerID { get; set; }

        public string Sponsor { get; set; } = string.Empty;

        public string ProjectStatus { get; set; } = string.Empty;

        public decimal ProgressPercent { get; set; }

        public decimal Budget { get; set; }

        public int CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; }
    }
}