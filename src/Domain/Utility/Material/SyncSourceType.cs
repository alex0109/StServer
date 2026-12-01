namespace Domain.Utility.Material;

// Where a locked copy takes its content from
public enum SyncSourceType
{
    // A library item's snapshot
    Library = 1,
    // Another user's material, for study groups later
    Material = 2,
}
