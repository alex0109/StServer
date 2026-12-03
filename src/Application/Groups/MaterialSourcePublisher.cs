using System.Security.Cryptography;
using System.Text;
using Application.Interfaces;
using Application.Library;
using Domain.Entities;
using Domain.Utility.Note;

namespace Application.Groups;

public sealed record PublishedSource(LibrarySnapshot Snapshot, int Version);

// Turns an owner's material into what group members' copies follow. Rebuilt from the material every time it is
// asked for; the version goes up only when the result differs, so asking often is cheap for the copies
public class MaterialSourcePublisher
{
    private readonly IStudyGroupRepository _groups;
    private readonly TimeProvider _time;

    public MaterialSourcePublisher(IStudyGroupRepository groups, TimeProvider time)
    {
        _groups = groups;
        _time = time;
    }

    // Null when the material is gone
    public async Task<PublishedSource?> PublishAsync(Guid materialId)
    {
        var material = await _groups.GetMaterialForSnapshotAsync(materialId);
        if (material is null) return null;

        var snapshot = ForGroup(material);
        var hash = Hash(snapshot);
        var now = _time.GetUtcNow().UtcDateTime;

        var stored = await _groups.GetSourceSnapshotAsync(materialId);
        if (stored is null)
        {
            stored = new MaterialSourceSnapshot
            {
                MaterialId = materialId,
                Version = 1,
                Hash = hash,
                Snapshot = LibrarySnapshotJson.ToDocument(snapshot),
                UpdatedAt = now,
            };
            await _groups.AddSourceSnapshotAsync(stored);
            await _groups.SaveChangesAsync();
        }
        else if (stored.Hash != hash)
        {
            stored.Version++;
            stored.Hash = hash;
            stored.Snapshot = LibrarySnapshotJson.ToDocument(snapshot);
            stored.UpdatedAt = now;
            await _groups.SaveChangesAsync();
        }

        return new PublishedSource(snapshot, stored.Version);
    }

    // The material as the library would take it, without essays: those are the owner's own writing
    public static LibrarySnapshot ForGroup(Material material)
    {
        var snapshot = LibrarySnapshotMapper.FromMaterial(material);
        snapshot.Notes.RemoveAll(x => x.Type == NoteType.essay);
        return snapshot;
    }

    public static string Hash(LibrarySnapshot snapshot)
    {
        using var document = LibrarySnapshotJson.ToDocument(snapshot);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(document.RootElement.GetRawText())));
    }
}
