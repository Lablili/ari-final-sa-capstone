using System;
using System.ComponentModel.DataAnnotations;

namespace ari_final_sa_capstone.Models
{
    public class SystemAuditLog
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public DateTime Timestamp { get; set; } = DateTime.Now;

        [Required]
        [MaxLength(150)]
        public string Actor { get; set; } = "system";

        [Required]
        [MaxLength(500)]
        public string OperationDescription { get; set; } = string.Empty;

        [MaxLength(100)]
        public string SourceHost { get; set; } = "localhost";
    }
}
