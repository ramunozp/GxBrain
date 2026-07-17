using System;

namespace GxBrain.Core.Models
{
    public class RecycleBinEntry
    {
        public long      Id          { get; set; }
        public string    KbPath      { get; set; }
        public string    ObjectName  { get; set; }
        public string    ObjectType  { get; set; }
        public string    XpzBase64   { get; set; }
        public DateTime  DeletedAt   { get; set; }
        public DateTime? RestoredAt  { get; set; }
    }
}
