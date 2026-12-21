using System;
using System.ComponentModel.DataAnnotations;

namespace ChicksNDrip.Models
{
    /// <summary>
    /// One row for every record that is removed from the system. It is written in the same database
    /// transaction as the deletion, so a record can never disappear without leaving a trace.
    /// </summary>
    public class AuditLog
    {
        public int AuditLogID { get; set; }

        [Required, StringLength(60)]
        public string TableName { get; set; }

        [Required, StringLength(100)]
        public string RecordID { get; set; }

        // DELETE, DEACTIVATE (a product with sales history is hidden instead), CLEAR_TEST, WIPE_ALL
        [Required, StringLength(20)]
        public string Action { get; set; }

        // JSON copy of the key details of the record before it was removed.
        public string OldValues { get; set; }

        // Signed-in username and user ID.
        [Required, StringLength(100)]
        public string PerformedBy { get; set; }

        [StringLength(500)]
        public string Reason { get; set; }

        public DateTime Timestamp { get; set; }
    }
}
