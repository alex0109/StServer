using Domain.Utility.Material;

namespace Application.Materials;

public sealed record MaterialTypeInfo(MaterialType Type, MaterialTemplate Template, MaterialFirstScreen FirstScreen);

// One place for what each kind of material starts with and opens on. Descriptions are the client's texts
public static class MaterialTypeRegistry
{
    public static readonly IReadOnlyList<MaterialTypeInfo> All =
    [
        new(MaterialType.article, MaterialTemplate.None, MaterialFirstScreen.Text),
        new(MaterialType.video, MaterialTemplate.None, MaterialFirstScreen.VideoLink),
        new(MaterialType.practice, MaterialTemplate.None, MaterialFirstScreen.CreateQuestion),
        new(MaterialType.test, MaterialTemplate.Test, MaterialFirstScreen.Questions),
        new(MaterialType.lecture, MaterialTemplate.LectureNotes, MaterialFirstScreen.Note),
        new(MaterialType.book, MaterialTemplate.BookChapter, MaterialFirstScreen.Note),
        new(MaterialType.course, MaterialTemplate.CourseDictionary, MaterialFirstScreen.Dictionary),
        new(MaterialType.podcast, MaterialTemplate.None, MaterialFirstScreen.Text),
        new(MaterialType.document, MaterialTemplate.None, MaterialFirstScreen.Text),
        new(MaterialType.topic, MaterialTemplate.TopicPlan, MaterialFirstScreen.Note),
    ];

    private static readonly Dictionary<MaterialType, MaterialTypeInfo> ByType = All.ToDictionary(x => x.Type);

    public static MaterialTypeInfo For(MaterialType type) =>
        ByType.TryGetValue(type, out var info) ? info : new MaterialTypeInfo(type, MaterialTemplate.None, MaterialFirstScreen.Text);
}
