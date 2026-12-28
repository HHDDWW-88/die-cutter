namespace Plugin.EdgeDetection.Models
{
    
    public enum MorphMode { None = 0, Open = 1, Close = 2, FillUp = 3, OpenClose = 4, CloseOpen = 5 }
    public enum SortFeature { Area = 0, Row = 1, Column = 2 }
    public enum SortDirection { Asc = 0, Desc = 1 }
    public enum DefectKind { Damage = 0, Bare = 1 }
}

