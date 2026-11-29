using Domain.Entities;

namespace Application.Interfaces;

// Puts activity events into the save the service is about to make: they are written by its own
// SaveChangesAsync (inside its transaction when there is one), so a failed action records nothing.
// Called from Application services next to the action, never from endpoints
public interface IMaterialActivityRecorder
{
    void Record(MaterialActivityEvent activity);

    // An undone action takes its event with it, in the same save
    Task ForgetAsync(string dedupeKey);
}
