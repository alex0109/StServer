using Application.DTOs.RichTextDocument;
using Application.Profile;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Note;

namespace Application.Materials;

// The rows a template adds to a new material; none for a template that only sets the test
public sealed record MaterialTemplateRows(Note? Note, Dictionary? Dictionary);

// Starting content of a material made from scratch, in the interface language
public static class MaterialTemplates
{
    public const int TestMinutes = 30;

    private sealed record Texts(
        string Notes, string MainPoints, string Terms, string Questions,
        string Chapter, string Words, string AnswerPlan, string Introduction, string KeyPoints, string Conclusion);

    private static readonly Dictionary<string, Texts> ByLanguage = new()
    {
        ["uk"] = new("Конспект", "Головне", "Терміни", "Питання",
            "Розділ 1", "Слова", "План відповіді", "Вступ", "Головні думки", "Висновок"),
        ["en-GB"] = new("Notes", "Main points", "Terms", "Questions",
            "Chapter 1", "Words", "Answer plan", "Introduction", "Key points", "Conclusion"),
        ["nb"] = new("Notater", "Hovedpunkter", "Begreper", "Spørsmål",
            "Kapittel 1", "Ord", "Svarplan", "Innledning", "Hovedpunkter", "Avslutning"),
    };

    // An interface language the texts exist in; otherwise English
    public static string LanguageOf(string? requested, string? profile) =>
        ProfileLanguages.IsInterface(requested) ? requested!
        : ProfileLanguages.IsInterface(profile) ? profile!
        : "en-GB";

    // What a dictionary of words is called in an interface language
    public static string WordsTitle(string language) => (ByLanguage.GetValueOrDefault(language) ?? ByLanguage["en-GB"]).Words;

    public static MaterialTemplateRows Apply(Material material, Assessment assessment, MaterialTemplate template, string language, DateTime now)
    {
        var texts = ByLanguage.GetValueOrDefault(language) ?? ByLanguage["en-GB"];

        switch (template)
        {
            case MaterialTemplate.Test:
                // Every level: an empty list means all of them
                assessment.TimerMinutes = TestMinutes;
                assessment.Difficulties = [];
                return new MaterialTemplateRows(null, null);

            case MaterialTemplate.LectureNotes:
                return new MaterialTemplateRows(TextNote(material, texts.Notes, now,
                [
                    Heading(texts.MainPoints), Paragraph(),
                    Heading(texts.Terms), Paragraph(),
                    Heading(texts.Questions), Paragraph(),
                ]), null);

            case MaterialTemplate.BookChapter:
                return new MaterialTemplateRows(TextNote(material, texts.Chapter, now, [Paragraph()]), null);

            case MaterialTemplate.TopicPlan:
                return new MaterialTemplateRows(TextNote(material, texts.AnswerPlan, now,
                [
                    new Node
                    {
                        Type = "orderedList",
                        Content = [ListItem(texts.Introduction), ListItem(texts.KeyPoints), ListItem(texts.Conclusion)],
                    },
                ]), null);

            case MaterialTemplate.CourseDictionary:
                return new MaterialTemplateRows(null, new Dictionary
                {
                    Id = Guid.NewGuid(),
                    UserId = material.UserId,
                    MaterialId = material.Id,
                    Title = texts.Words,
                    CreatedAt = now,
                    UpdatedAt = now,
                });

            default:
                return new MaterialTemplateRows(null, null);
        }
    }

    private static Note TextNote(Material material, string title, DateTime now, List<Node> content) => new()
    {
        Id = Guid.NewGuid(),
        UserId = material.UserId,
        MaterialId = material.Id,
        Title = title,
        Type = NoteType.text,
        TextContent = RichTextJson.ToStored(new RichTextDocument { Type = "doc", Content = content }),
        Order = 0,
        CreatedAt = now,
        UpdatedAt = now,
    };

    private static Node Heading(string text) => new()
    {
        Type = "heading",
        Attrs = new Dictionary<string, object?> { ["level"] = 2 },
        Content = [new Node { Type = "text", Text = text }],
    };

    private static Node Paragraph() => new() { Type = "paragraph" };

    private static Node ListItem(string text) => new()
    {
        Type = "listItem",
        Content = [new Node { Type = "paragraph", Content = [new Node { Type = "text", Text = text }] }],
    };
}
