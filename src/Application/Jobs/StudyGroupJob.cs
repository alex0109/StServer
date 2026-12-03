using Application.Interfaces;

namespace Application.Jobs;

public class StudyGroupJob
{
    private readonly IStudyGroupService _groups;

    public StudyGroupJob(IStudyGroupService groups)
    {
        _groups = groups;
    }

    // Members' copies catch up with what the owner changed; a deleted material ends its groups
    public Task SyncSources() => _groups.SyncSourcesAsync();

    // Hourly: groups whose day ended get it written, in their own time zone
    public Task CloseDays() => _groups.CloseDaysAsync();
}
